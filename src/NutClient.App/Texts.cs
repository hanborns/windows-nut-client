using System.Globalization;
using Microsoft.Windows.ApplicationModel.Resources;
using NutClient.Core;

namespace NutClient.App;

/// <summary>Localized texts from Strings\LANGUAGE\Resources.resw. A new language only needs another folder there.</summary>
public static class Texts
{
    private static readonly ResourceLoader Loader = new();

    public static string Get(string key)
    {
        var text = Loader.GetString(key);
        return text.Length > 0 ? text : key;
    }

    public static string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, Get(key), args);

    /// <summary>Exact countdown such as 4:32 or 1:04:32.</summary>
    public static string Countdown(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Ceiling(Math.Clamp(seconds, 0, 30 * 86400)));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>Rounded duration such as "45 s", "18 min" or "2 h 5 min".</summary>
    public static string Duration(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 30 * 86400));
        if (t.TotalSeconds < 120) return Format("DurationSeconds", (int)t.TotalSeconds);
        return t.TotalMinutes < 60 ? Format("DurationMinutes", (int)t.TotalMinutes) : Format("DurationHours", (int)t.TotalHours, t.Minutes);
    }

    public static string Problem(ConnectionProblem problem) => Get($"Problem_{problem}");

    public static string Reason(ShutdownReason reason) => Get($"Reason_{reason}");

    public static string EventTitle(EventEntry e) => Get($"Event_{e.Kind}");

    public static string EventDetail(EventEntry e) =>
        e.Reason != ShutdownReason.None ? Reason(e.Reason) : e.Ups is { } ups ? Format("EventUps", ups) : "";

    /// <summary>Short state for headline and tooltip.</summary>
    public static string Status(AppState state)
    {
        if (!state.ServiceAvailable) return Get(state.Contacted ? "Status_NoService" : "Status_Connecting");
        if (!state.Configured) return Get("Status_NotConfigured");
        if (state.Snapshot.Plan.Initiated) return Get("Status_ShuttingDown");
        return state.PrimaryUps is { } ups ? Status(ups) : Get("Status_Connecting");
    }

    public static string Status(UpsSnapshot ups)
    {
        if (ups.ForcedShutdown) return Get("Status_Fsd");
        if (ups.LowBattery) return Get("Status_Low");
        if (ups.OnBattery) return Get("Status_Battery");
        return ups.Connection switch
        {
            ConnectionState.Connected => Get("Status_Online"),
            ConnectionState.Lost => Get("Status_Lost"),
            _ => Get("Status_Connecting"),
        };
    }

    /// <summary>What will happen on a power failure with this configuration.</summary>
    public static string Plan(ClientConfig config) => config.WarnOnly ? Get("Plan_WarnOnly") : Plan(config.Shutdown);

    /// <summary>When the PC shuts down with these settings.</summary>
    public static string Plan(ShutdownConfig s) => s.Mode switch
    {
        ShutdownMode.Immediate => Format("Plan_Immediate", Duration(s.DebounceSeconds)),
        ShutdownMode.Delay => Format("Plan_Delay", Duration(s.DelaySeconds)),
        ShutdownMode.FsdOffset when s.FsdOffsetSeconds < 0 => Format("Plan_Before", Duration(-s.FsdOffsetSeconds)),
        ShutdownMode.FsdOffset when s.FsdOffsetSeconds > 0 => Format("Plan_After", Duration(s.FsdOffsetSeconds)),
        _ => Get("Plan_Fsd"),
    };
}
