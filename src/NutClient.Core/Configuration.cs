using System.Text.Json.Serialization;

namespace NutClient.Core;

public enum TlsMode
{
    /// <summary>Use STARTTLS when the server offers it, otherwise plain text.</summary>
    Automatic,
    Off,
    /// <summary>Encryption required, any certificate accepted (typical self-signed NUT server).</summary>
    Required,
    /// <summary>Encryption required and the certificate must be trusted by Windows.</summary>
    RequiredVerified,
}

public enum ShutdownMode
{
    Immediate,
    Delay,
    Fsd,
    FsdOffset,
}

// The configuration records use "set" instead of "init" on purpose: with "init", the JSON source generator replaces
// properties missing in the file by null or 0 instead of keeping the defaults below.

/// <summary>One UPS feeding this PC. The configuration holds a list so that servers with redundant supplies fit in.</summary>
public sealed record UpsConfig
{
    public string Id { get; set; } = "ups1";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 3493;
    public string UpsName { get; set; } = "";
    public string Username { get; set; } = "";

    /// <summary>
    /// Clear text only in memory and on the way to the service. Null means "unchanged" when saving, and
    /// "not disclosed" when the service reports its configuration.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>Set by the service when a password is stored.</summary>
    public bool HasPassword { get; set; }
    public TlsMode Tls { get; set; } = TlsMode.Automatic;

    /// <summary>How many of the PC's power supplies this UPS feeds.</summary>
    public int PowerValue { get; set; } = 1;
}

public sealed record ShutdownConfig
{
    public ShutdownMode Mode { get; set; } = ShutdownMode.Fsd;

    /// <summary>Ignores short power dips in <see cref="ShutdownMode.Immediate"/>.</summary>
    public int DebounceSeconds { get; set; } = 5;
    public int DelaySeconds { get; set; } = 300;

    /// <summary>Negative: before the expected FSD (estimate). Positive: after the FSD was received.</summary>
    public int FsdOffsetSeconds { get; set; } = -60;

    /// <summary>Shut down when the server stays unreachable this long while the UPS was last seen on battery.</summary>
    public int ConnectionLostSeconds { get; set; } = 30;
}

public sealed record ClientConfig
{
    public int Version { get; set; } = 1;
    public IReadOnlyList<UpsConfig> Ups { get; set; } = [];

    /// <summary>Number of working supplies the PC needs (upsmon: MINSUPPLIES).</summary>
    public int MinSupplies { get; set; } = 1;
    public ShutdownConfig Shutdown { get; set; } = new();

    /// <summary>Only log the shutdown instead of performing it.</summary>
    public bool TestMode { get; set; }

    /// <summary>The PC has its own battery: only warn, and stay quiet when the server is out of reach on the road.</summary>
    public bool LaptopMode { get; set; }

    /// <summary>Shut down like any other PC even in <see cref="LaptopMode"/>.</summary>
    public bool LaptopShutdown { get; set; }

    /// <summary>Nothing shuts this PC down, not even an FSD.</summary>
    [JsonIgnore]
    public bool WarnOnly => LaptopMode && !LaptopShutdown;

    public static bool IsValidHost(string host) =>
        host.Length is > 0 and <= 255 && Uri.CheckHostName(host) != UriHostNameType.Unknown;

    public static bool IsValidUpsName(string name) =>
        name.Length is > 0 and <= 255 && !name.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or '\\');

    /// <summary>Returns null when valid, otherwise a short technical description.</summary>
    public string? Validate()
    {
        if (Ups is null || Shutdown is null || Ups.Any(u => u is null)) return "missing section";
        if (Ups.Count > 16) return "too many UPS entries";
        if (Ups.Select(u => u.Id).Distinct().Count() != Ups.Count) return "duplicate UPS id";
        foreach (var u in Ups)
        {
            if (string.IsNullOrEmpty(u.Id)) return "missing UPS id";
            if (!IsValidHost(u.Host ?? "")) return "invalid host";
            if (u.Port is < 1 or > 65535) return "invalid port";
            if (!IsValidUpsName(u.UpsName ?? "")) return "invalid UPS name";
            if (u.Username is null || u.Username.Any(char.IsControl)) return "invalid user name";
            if (u.Password?.Any(char.IsControl) == true) return "invalid password";
            if (u.PowerValue is < 0 or > 16) return "invalid power value";
            if (!Enum.IsDefined(u.Tls)) return "invalid TLS mode";
        }
        if (Ups.Count > 0 && (MinSupplies < 1 || MinSupplies > Ups.Sum(u => u.PowerValue))) return "invalid number of supplies";
        var s = Shutdown;
        if (!Enum.IsDefined(s.Mode)) return "invalid shutdown mode";
        if (s.DebounceSeconds is < 0 or > 300) return "invalid debounce time";
        if (s.DelaySeconds is < 0 or > 86400) return "invalid delay";
        if (s.FsdOffsetSeconds is < -86400 or > 3600) return "invalid FSD offset";
        if (s.ConnectionLostSeconds is < 5 or > 3600) return "invalid connection timeout";
        return null;
    }
}
