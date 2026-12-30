using System.Globalization;

namespace NutClient.Core;

/// <summary>One successful poll of a UPS.</summary>
public sealed class UpsReading
{
    private readonly HashSet<string> _flags;

    public UpsReading(IReadOnlyDictionary<string, string> variables)
    {
        Variables = variables;
        _flags = [.. (variables.GetValueOrDefault("ups.status") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)];
    }

    public IReadOnlyDictionary<string, string> Variables { get; }

    public bool Has(string flag) => _flags.Contains(flag);

    /// <summary>A calibration runs on battery on purpose and must not shut anything down (same as upsmon).</summary>
    public bool OnBattery => Has("OB") && !Has("CAL");
    public bool LowBattery => Has("LB");
    public bool ForcedShutdown => Has("FSD");
    public bool ReplaceBattery => Has("RB");

    public double? Charge => Number("battery.charge");
    public double? RuntimeSeconds => Number("battery.runtime");

    public double? Number(string name) =>
        Variables.TryGetValue(name, out var text)
        && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
        && double.IsFinite(value) ? value : null;

    /// <summary>
    /// Estimated seconds until the UPS reports a low battery, which is when the primary normally issues the FSD.
    /// Null when the UPS does not report a runtime.
    /// </summary>
    public double? SecondsUntilLow
    {
        get
        {
            if (RuntimeSeconds is not { } runtime) return null;
            var left = runtime - (Number("battery.runtime.low") ?? 120);
            if (Charge is > 0 and { } charge && Number("battery.charge.low") is { } low)
                left = Math.Min(left, runtime * (charge - low) / charge);
            return Math.Max(0, left);
        }
    }
}
