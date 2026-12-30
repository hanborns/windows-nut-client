namespace NutClient.Core;

public enum ShutdownReason
{
    None,
    OnBattery,
    DelayElapsed,
    ForcedShutdown,
    BeforeForcedShutdown,
    LowBattery,
    ConnectionLost,
}

/// <param name="At">Time at which the PC must shut down, null when nothing is scheduled.</param>
/// <param name="Estimated">The time depends on the runtime estimate of the UPS and will move.</param>
/// <param name="Binding">False when the time is a forecast for display only and does not trigger anything.</param>
public readonly record struct ShutdownPlan(TimeSpan? At, ShutdownReason Reason, bool Estimated, bool Binding)
{
    public static readonly ShutdownPlan None = new(null, ShutdownReason.None, false, false);
}

/// <summary>
/// Tracks one UPS over time. All times come from a monotonic clock so that clock corrections cannot move a deadline.
/// </summary>
public sealed class UpsTracker(int powerValue = 1)
{
    /// <summary>How long a primary normally takes between low battery and FSD (upsmon default HOSTSYNC).</summary>
    public static readonly TimeSpan HostSync = TimeSpan.FromSeconds(15);

    private TimeSpan _readAt;
    private TimeSpan? _lowEstimateSince;

    public int PowerValue { get; } = powerValue;
    public UpsReading? Reading { get; private set; }
    public TimeSpan? OnBatterySince { get; private set; }
    public TimeSpan? LowBatterySince { get; private set; }
    public TimeSpan? ForcedShutdownSince { get; private set; }
    public TimeSpan? DisconnectedSince { get; private set; }

    public void Update(UpsReading reading, TimeSpan now)
    {
        Reading = reading;
        _readAt = now;
        DisconnectedSince = null;
        OnBatterySince = reading.OnBattery ? OnBatterySince ?? now : null;
        LowBatterySince = reading.OnBattery && reading.LowBattery ? LowBatterySince ?? now : null;

        // An FSD is final. upsd only forgets it when it was restarted, so mains power without FSD ends it.
        if (reading.ForcedShutdown) ForcedShutdownSince ??= now;
        else if (!reading.OnBattery) ForcedShutdownSince = null;

        if (!reading.OnBattery) _lowEstimateSince = null;
    }

    public void Disconnected(TimeSpan now) => DisconnectedSince ??= now;

    /// <summary>Forgets everything after the PC slept: old readings say nothing about the present.</summary>
    public void Reset()
    {
        Reading = null;
        OnBatterySince = LowBatterySince = ForcedShutdownSince = DisconnectedSince = _lowEstimateSince = null;
    }

    public ShutdownPlan Evaluate(ShutdownConfig config, TimeSpan now)
    {
        var plan = ShutdownPlan.None;

        void Consider(TimeSpan at, ShutdownReason reason, bool estimated = false)
        {
            if (plan.At is null || at < plan.At) plan = new ShutdownPlan(at, reason, estimated, true);
        }

        var offset = config.Mode == ShutdownMode.FsdOffset ? TimeSpan.FromSeconds(config.FsdOffsetSeconds) : TimeSpan.Zero;
        var after = offset > TimeSpan.Zero ? offset : TimeSpan.Zero;

        if (ForcedShutdownSince is { } fsd) Consider(fsd + after, ShutdownReason.ForcedShutdown);
        if (OnBatterySince is not { } battery) return plan;

        var waitsForFsd = config.Mode == ShutdownMode.Fsd || (config.Mode == ShutdownMode.FsdOffset && offset >= TimeSpan.Zero);

        // When waiting for the FSD, give the primary the time it needs to send it; otherwise it is never coming.
        // Once the FSD is there, its own deadline counts.
        if (LowBatterySince is { } low && !(waitsForFsd && ForcedShutdownSince is not null))
            Consider(waitsForFsd ? low + HostSync + after : low, ShutdownReason.LowBattery);

        if (DisconnectedSince is { } lost && ForcedShutdownSince is null)
            Consider(lost + TimeSpan.FromSeconds(config.ConnectionLostSeconds), ShutdownReason.ConnectionLost);

        switch (config.Mode)
        {
            case ShutdownMode.Immediate:
                Consider(battery + TimeSpan.FromSeconds(config.DebounceSeconds), ShutdownReason.OnBattery);
                break;
            case ShutdownMode.Delay:
                Consider(battery + TimeSpan.FromSeconds(config.DelaySeconds), ShutdownReason.DelayElapsed);
                break;
        }

        if (Reading?.SecondsUntilLow is { } secondsUntilLow)
        {
            var expectedFsd = _readAt + TimeSpan.FromSeconds(Math.Min(secondsUntilLow, 30 * 86400));
            if (config.Mode == ShutdownMode.FsdOffset && offset < TimeSpan.Zero)
            {
                // Some UPSes report nonsense right after switching to battery, so the estimate has to persist.
                var at = expectedFsd + offset;
                if (at <= now) _lowEstimateSince ??= now;
                else _lowEstimateSince = null;
                if (_lowEstimateSince is { } since) at = since + TimeSpan.FromSeconds(Math.Max(config.DebounceSeconds, 5));
                Consider(at, ShutdownReason.BeforeForcedShutdown, estimated: true);
            }
            else if (waitsForFsd && plan.At is null)
            {
                plan = new ShutdownPlan(expectedFsd + after, ShutdownReason.ForcedShutdown, true, false);
            }
        }
        return plan;
    }
}

public static class ShutdownEngine
{
    /// <summary>
    /// Combines all UPSes: the PC has to go down at the moment the remaining UPSes no longer feed enough supplies.
    /// Forecasts are only for display; use <paramref name="bindingOnly"/> to decide whether to shut down.
    /// </summary>
    public static ShutdownPlan Combine(
        IEnumerable<(ShutdownPlan Plan, int PowerValue)> supplies, int minSupplies, bool bindingOnly)
    {
        var all = supplies.ToList();
        var available = all.Sum(s => s.PowerValue);
        var binding = true;
        foreach (var (plan, power) in all
            .Where(s => s.Plan.At is not null && s.PowerValue > 0 && (s.Plan.Binding || !bindingOnly))
            .OrderBy(s => s.Plan.At))
        {
            binding &= plan.Binding;
            available -= power;
            if (available < minSupplies) return plan with { Binding = binding };
        }
        return ShutdownPlan.None;
    }
}
