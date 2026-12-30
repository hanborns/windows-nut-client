using System.Diagnostics;
using NutClient.Core;

namespace NutClient.Service;

/// <summary>
/// Copies every event to the Windows event log (Application, source NutClient) for administrators and monitoring tools.
/// The IDs are documented in the README and must never change their meaning.
/// </summary>
public sealed class WindowsEventLog(EventStore events, ILogger<WindowsEventLog> log) : IHostedService
{
    public const string Source = Ipc.ServiceName;

    public Task StartAsync(CancellationToken ct)
    {
        events.Added += Write;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        events.Added -= Write;
        return Task.CompletedTask;
    }

    private void Write(EventEntry entry)
    {
        try
        {
            var (id, type, text) = Describe(entry);
            // Limited, because the next step may be the shutdown and must not wait for a hanging event log.
            Task.Run(() => EventLog.WriteEntry(Source, text, type, id)).Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception e)
        {
            // A full or broken event log must not stop the monitoring.
            log.LogDebug(e, "The Windows event log is not available");
        }
    }

    public static (int Id, EventLogEntryType Type, string Text) Describe(EventEntry e)
    {
        const EventLogEntryType info = EventLogEntryType.Information, warning = EventLogEntryType.Warning, error = EventLogEntryType.Error;
        var (id, type, text) = e.Kind switch
        {
            EventKind.ServiceStarted => (100, info, "The NUT Client service has started."),
            EventKind.ConfigurationChanged => (101, info, "The settings were changed."),
            EventKind.PowerLost => (200, warning, "Power failure: the PC is running on UPS power."),
            EventKind.PowerRestored => (201, info, "Mains power is back."),
            EventKind.LowBattery => (202, warning, "The UPS battery is low."),
            EventKind.ForcedShutdown => (203, warning, "The NUT server ordered the shutdown (FSD)."),
            EventKind.ReplaceBattery => (204, warning, "The UPS battery should be replaced."),
            EventKind.ConnectionLost => (300, warning, "The connection to the UPS was lost."),
            EventKind.ConnectionRestored => (301, info, "The connection to the UPS was restored."),
            EventKind.LoginDenied => (302, warning, "The NUT server rejected the user name or password."),
            EventKind.ShutdownStarted => (400, warning, "Windows is being shut down."),
            EventKind.ShutdownSimulated => (401, warning, "Test mode: Windows would be shut down now."),
            EventKind.ShutdownFailed => (402, error, "Windows could not be shut down."),
            _ => (999, warning, e.Kind.ToString()),
        };
        if (e.Ups is { } ups) text += $"\r\nUPS: {ups}";
        if (e.Reason != ShutdownReason.None) text += $"\r\nReason: {Reason(e.Reason)}";
        return (id, type, text);
    }

    private static string Reason(ShutdownReason reason) => reason switch
    {
        ShutdownReason.OnBattery => "The power failed.",
        ShutdownReason.DelayElapsed => "The delay after the power failure is over.",
        ShutdownReason.ForcedShutdown => "The NUT server ordered the shutdown (FSD).",
        ShutdownReason.BeforeForcedShutdown => "The shutdown order (FSD) is expected soon.",
        ShutdownReason.LowBattery => "The UPS battery is low.",
        ShutdownReason.ConnectionLost => "The NUT server became unreachable during the power failure.",
        _ => reason.ToString(),
    };
}
