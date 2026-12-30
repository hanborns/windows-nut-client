using NutClient.Core;

namespace NutClient.Tests;

public class EngineTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static UpsReading Read(string status, double? runtime = null, params (string, string)[] more)
    {
        var v = new Dictionary<string, string> { ["ups.status"] = status };
        if (runtime is { } r) v["battery.runtime"] = r.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var (k, x) in more) v[k] = x;
        return new UpsReading(v);
    }

    private static ShutdownConfig Offset(int s) => new() { Mode = ShutdownMode.FsdOffset, FsdOffsetSeconds = s };

    [Theory]
    [InlineData(ShutdownMode.Immediate, 105)]
    [InlineData(ShutdownMode.Delay, 400)]
    public void Timed_modes_start_at_power_loss(ShutdownMode mode, double expected)
    {
        var t = new UpsTracker();
        t.Update(Read("OL"), S(90));
        Assert.Null(t.Evaluate(new() { Mode = mode }, S(90)).At);
        t.Update(Read("OB DISCHRG"), S(100));
        t.Update(Read("OB DISCHRG"), S(102));
        var plan = t.Evaluate(new() { Mode = mode }, S(102));
        Assert.Equal(S(expected), plan.At);
        Assert.True(plan.Binding);
    }

    [Fact]
    public void Returning_power_cancels()
    {
        var t = new UpsTracker();
        t.Update(Read("OB LB"), S(0));
        t.Update(Read("OL CHRG LB"), S(4));
        foreach (var mode in Enum.GetValues<ShutdownMode>())
            Assert.Null(t.Evaluate(new() { Mode = mode }, S(1000)).At);
    }

    [Fact]
    public void Fsd_applies_in_every_mode_even_on_mains()
    {
        foreach (var mode in Enum.GetValues<ShutdownMode>())
        {
            var t = new UpsTracker();
            t.Update(Read("FSD OL"), S(50));
            Assert.Equal(new ShutdownPlan(S(50), ShutdownReason.ForcedShutdown, false, true), t.Evaluate(new() { Mode = mode }, S(50)));
        }
    }

    [Fact]
    public void Offset_after_fsd()
    {
        var t = new UpsTracker();
        t.Update(Read("OB LB", 60), S(0));
        // Fallback if no FSD arrives: HOSTSYNC plus the offset.
        Assert.Equal(S(15 + 10), t.Evaluate(Offset(10), S(0)).At);
        t.Update(Read("FSD OB LB", 60), S(2));
        Assert.Equal(S(12), t.Evaluate(Offset(10), S(3)).At);
        t.Disconnected(S(5));
        Assert.Equal(S(12), t.Evaluate(Offset(10), S(8)).At);
    }

    [Fact]
    public void Offset_before_expected_fsd()
    {
        var t = new UpsTracker();
        t.Update(Read("OB", 1000, ("battery.runtime.low", "200")), S(100));
        var plan = t.Evaluate(Offset(-60), S(100));
        Assert.Equal(S(100 + 800 - 60), plan.At);
        Assert.True(plan is { Estimated: true, Binding: true });
    }

    [Fact]
    public void Offset_before_uses_charge_threshold_when_it_comes_first()
    {
        var t = new UpsTracker();
        t.Update(Read("OB", 1000, ("battery.runtime.low", "0"), ("battery.charge", "100"), ("battery.charge.low", "50")), S(0));
        Assert.Equal(S(440), t.Evaluate(Offset(-60), S(0)).At);
    }

    [Fact]
    public void A_short_glitch_in_the_estimate_does_not_shut_down()
    {
        var t = new UpsTracker();
        t.Update(Read("OB", 0), S(0));
        Assert.Equal(S(5), t.Evaluate(Offset(-60), S(0)).At);
        t.Update(Read("OB", 2000), S(2));
        Assert.True(t.Evaluate(Offset(-60), S(6)).At > S(1000));
        t.Update(Read("OB", 100), S(1000));
        Assert.Equal(S(1005), t.Evaluate(Offset(-60), S(1000)).At);
        t.Update(Read("OB", 100), S(1004));
        Assert.Equal(S(1005), t.Evaluate(Offset(-60), S(1005)).At);
    }

    [Fact]
    public void Offset_before_falls_back_to_low_battery_without_runtime()
    {
        var t = new UpsTracker();
        t.Update(Read("OB"), S(0));
        Assert.Null(t.Evaluate(Offset(-60), S(1)).At);
        t.Update(Read("OB LB"), S(9));
        Assert.Equal(S(9), t.Evaluate(Offset(-60), S(9)).At);
    }

    [Fact]
    public void Fsd_mode_only_forecasts_until_fsd()
    {
        var t = new UpsTracker();
        t.Update(Read("OB", 500), S(0));
        var plan = t.Evaluate(new() { Mode = ShutdownMode.Fsd }, S(0));
        Assert.Equal(S(380), plan.At);
        Assert.False(plan.Binding);
        Assert.Null(ShutdownEngine.Combine([(plan, 1)], 1, bindingOnly: true).At);
    }

    [Fact]
    public void Lost_connection_matters_only_on_battery()
    {
        var c = new ShutdownConfig { Mode = ShutdownMode.Fsd, ConnectionLostSeconds = 30 };
        var t = new UpsTracker();
        t.Disconnected(S(0));
        Assert.Null(t.Evaluate(c, S(999)).At);
        t.Update(Read("OL"), S(1000));
        t.Disconnected(S(1005));
        Assert.Null(t.Evaluate(c, S(2000)).At);
        t.Update(Read("OB"), S(2000));
        t.Disconnected(S(2002));
        t.Disconnected(S(2010));
        Assert.Equal(new ShutdownPlan(S(2032), ShutdownReason.ConnectionLost, false, true), t.Evaluate(c, S(2010)));
    }

    [Fact]
    public void Calibration_is_ignored()
    {
        var t = new UpsTracker();
        t.Update(Read("OB CAL LB", 10), S(0));
        Assert.Null(t.Evaluate(new() { Mode = ShutdownMode.Immediate }, S(100)).At);
    }

    [Fact]
    public void Redundant_supplies_wait_for_the_second_ups()
    {
        static ShutdownPlan P(double at, bool binding = true) => new(S(at), ShutdownReason.LowBattery, false, binding);
        Assert.Null(ShutdownEngine.Combine([(P(5), 1), (ShutdownPlan.None, 1)], 1, true).At);
        Assert.Equal(S(9), ShutdownEngine.Combine([(P(9), 1), (P(5), 1)], 1, true).At);
        Assert.Equal(S(5), ShutdownEngine.Combine([(P(9), 1), (P(5), 1)], 2, true).At);
        // A forecast must not hide the binding deadline of another UPS.
        Assert.Equal(S(9), ShutdownEngine.Combine([(P(9), 1), (P(5, false), 1)], 2, true).At);
    }

    [Fact]
    public void Validation()
    {
        var ok = new ClientConfig { Ups = [new UpsConfig { Host = "nas.local", UpsName = "ups" }] };
        Assert.Null(ok.Validate());
        Assert.Null(new ClientConfig().Validate());
        Assert.NotNull((ok with { MinSupplies = 2 }).Validate());
        Assert.NotNull((ok with { Ups = [ok.Ups[0] with { UpsName = "a\nLOGOUT" }] }).Validate());
        Assert.NotNull((ok with { Ups = [ok.Ups[0] with { Password = "a\nb" }] }).Validate());
        Assert.NotNull((ok with { Shutdown = new() { DelaySeconds = -1 } }).Validate());
    }
}
