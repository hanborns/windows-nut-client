using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using NutClient.Core;

namespace NutClient.App;

/// <summary>Windows notifications for events of the service.</summary>
public static class Notifier
{
    private static TrayIcon? _fallback;
    private static bool _registered;

    public static void Initialize(TrayIcon fallback, Action onClick)
    {
        _fallback = fallback;
        try
        {
            if (!AppNotificationManager.IsSupported()) return;
            AppNotificationManager.Default.NotificationInvoked += (_, _) => onClick();
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception)
        {
            // Without registration the tray icon shows the notifications.
        }
    }

    public static void Shutdown()
    {
        if (_registered) AppNotificationManager.Default.Unregister();
    }

    public static void Show(EventEntry entry)
    {
        if (entry.Kind is EventKind.ServiceStarted or EventKind.ConfigurationChanged) return;

        var state = App.Current.State;
        // A laptop on the road cannot reach the server. That only matters during a power failure.
        if (state.Config.LaptopMode && !state.OutageActive && entry.Kind is EventKind.ConnectionLost or EventKind.ConnectionRestored) return;

        var urgent = entry.Kind is EventKind.PowerLost or EventKind.LowBattery or EventKind.ForcedShutdown
            or EventKind.ShutdownStarted or EventKind.ShutdownFailed;
        var title = entry.Kind == EventKind.PowerLost && state.Config.WarnOnly ? Texts.Get("OverlayTitleLaptop") : Texts.EventTitle(entry);
        var text = entry.Kind == EventKind.PowerLost
            ? Texts.Plan(state.Config)
            : Texts.EventDetail(entry);

        if (_registered)
        {
            try
            {
                var builder = new AppNotificationBuilder().AddText(title);
                if (text.Length > 0) builder.AddText(text);
                // Urgent notifications get through "do not disturb" if the user allows it.
                if (urgent && AppNotificationBuilder.IsUrgentScenarioSupported()) builder.SetScenario(AppNotificationScenario.Urgent);
                var notification = builder.BuildNotification();
                // "Power is back" replaces "power failure" instead of piling up.
                notification.Tag = entry.Kind is EventKind.PowerLost or EventKind.PowerRestored or EventKind.LowBattery ? "power"
                    : entry.Kind is EventKind.ConnectionLost or EventKind.ConnectionRestored ? "connection" : entry.Kind.ToString();
                notification.ExpiresOnReboot = true;
                AppNotificationManager.Default.Show(notification);
                return;
            }
            catch (Exception)
            {
                // Fall through to the tray icon.
            }
        }
        _fallback?.ShowBalloon(title, text, urgent);
    }
}
