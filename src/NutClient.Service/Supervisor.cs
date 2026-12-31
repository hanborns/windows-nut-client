using System.Diagnostics;
using System.Reflection;
using NutClient.Core;

namespace NutClient.Service;

/// <summary>Owns the monitors, decides when to shut down and publishes the state.</summary>
public sealed class Supervisor(ConfigStore store, EventStore events, IShutdownAction shutdown, ILogger<Supervisor> log)
    : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SleepGap = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetryShutdown = TimeSpan.FromSeconds(60);
    private static readonly string Version =
        typeof(Supervisor).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    private readonly Lock _configLock = new();
    private readonly object _sync = new();
    private List<UpsMonitor> _monitors = [];
    private CancellationTokenSource _monitorCts = new();
    private volatile bool _changed;
    private TimeSpan? _lastAttempt;
    private bool _initiated, _simulated;

    public event Action<ServiceSnapshot>? SnapshotPublished;
    public event Action<ClientConfig>? ConfigChanged;

    private static TimeSpan Now() => Stopwatch.GetElapsedTime(0);

    public void SaveConfig(ClientConfig config)
    {
        lock (_configLock)
        {
            store.Save(config);
            events.Add(EventKind.ConfigurationChanged);
            StartMonitors();
        }
        ConfigChanged?.Invoke(ConfigStore.WithoutPasswords(store.Current));
    }

    private void StartMonitors()
    {
        _monitorCts.Cancel();
        _monitorCts = new CancellationTokenSource();
        var token = _monitorCts.Token;
        void Report(EventKind kind, string ups)
        {
            if (!token.IsCancellationRequested) events.Add(kind, ups);
        }
        var config = store.Current;
        var monitors = config.Ups.Select(u => new UpsMonitor(u, config.WarnOnly, Now, _sync, Report, () => _changed = true)).ToList();
        lock (_sync)
        {
            _monitors = monitors;
            _simulated = false;
        }
        foreach (var m in monitors) _ = Task.Run(() => m.RunAsync(token), CancellationToken.None);
        _changed = true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        events.Add(EventKind.ServiceStarted);
        lock (_configLock) StartMonitors();

        var lastTick = Now();
        var lastPublished = TimeSpan.Zero;
        try
        {
            while (true)
            {
                await Task.Delay(Tick, stoppingToken);
                var now = Now();
                if (now - lastTick > SleepGap)
                {
                    // The PC slept. Deadlines from before are void until the UPS was read again.
                    log.LogInformation("Resumed after {Gap}, reconnecting", now - lastTick);
                    lock (_configLock) StartMonitors();
                }
                lastTick = now;

                try
                {
                    Decide(now);
                    var interval = TimeSpan.FromSeconds(AnyOnBattery() ? 1 : 5);
                    if (_changed || now - lastPublished >= interval)
                    {
                        _changed = false;
                        lastPublished = now;
                        SnapshotPublished?.Invoke(Snapshot());
                    }
                }
                catch (Exception e)
                {
                    log.LogError(e, "Unexpected error, monitoring continues");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _monitorCts.Cancel();
        }
    }

    private bool AnyOnBattery()
    {
        lock (_sync) return _monitors.Any(m => m.Tracker.OnBatterySince is not null);
    }

    /// <summary>Call while holding the lock.</summary>
    private ShutdownPlan Plan(TimeSpan now, bool bindingOnly)
    {
        var config = store.Current;
        if (config.WarnOnly) return ShutdownPlan.None;
        return ShutdownEngine.Combine(
            [.. _monitors.Select(m => (m.Tracker.Evaluate(config.Shutdown, now), m.Tracker.PowerValue))],
            config.MinSupplies, bindingOnly);
    }

    private void Decide(TimeSpan now)
    {
        ShutdownPlan plan;
        lock (_sync) plan = Plan(now, bindingOnly: true);
        if (plan.At is not { } at || at > now)
        {
            _simulated = false;
            return;
        }

        if (store.Current.TestMode)
        {
            if (!_simulated) events.Add(EventKind.ShutdownSimulated, reason: plan.Reason);
            _simulated = true;
            return;
        }

        if (_lastAttempt is { } last && now - last < RetryShutdown) return;
        _lastAttempt = now;
        if (!_initiated) events.Add(EventKind.ShutdownStarted, reason: plan.Reason);
        _initiated = true;
        _changed = true;
        if (!shutdown.ShutDown())
        {
            _initiated = false;
            events.Add(EventKind.ShutdownFailed, reason: plan.Reason);
        }
    }

    public ServiceSnapshot Snapshot()
    {
        lock (_sync)
        {
            var now = Now();
            var plan = Plan(now, bindingOnly: false);
            return new ServiceSnapshot
            {
                ServiceVersion = Version,
                Ups = [.. _monitors.Select(m => m.Snapshot(now))],
                Plan = new PlanSnapshot
                {
                    SecondsLeft = plan.At is { } at ? Math.Max(0, (at - now).TotalSeconds) : null,
                    Reason = plan.Reason,
                    Estimated = plan.Estimated,
                    Binding = plan.Binding,
                    Initiated = _initiated,
                },
            };
        }
    }
}
