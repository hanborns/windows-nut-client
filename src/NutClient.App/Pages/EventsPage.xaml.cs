using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NutClient.Core;

namespace NutClient.App.Pages;

public sealed class EventRow(EventEntry entry)
{
    private readonly (string Glyph, string Brush) _look = entry.Kind switch
    {
        EventKind.PowerRestored or EventKind.ConnectionRestored => ("\uE73E", "SystemFillColorSuccessBrush"),
        EventKind.PowerLost => ("\uE945", "SystemFillColorCautionBrush"),
        EventKind.ConnectionLost or EventKind.LoginDenied or EventKind.ReplaceBattery => ("\uE7BA", "SystemFillColorCautionBrush"),
        EventKind.LowBattery or EventKind.ForcedShutdown or EventKind.ShutdownFailed => ("\uE7BA", "SystemFillColorCriticalBrush"),
        EventKind.ShutdownStarted or EventKind.ShutdownSimulated => ("\uE7E8", "SystemFillColorCriticalBrush"),
        EventKind.ConfigurationChanged => ("\uE713", "SystemFillColorNeutralBrush"),
        _ => ("\uE946", "SystemFillColorNeutralBrush"),
    };

    public string Glyph => _look.Glyph;
    public Brush Brush => (Brush)Application.Current.Resources[_look.Brush];
    public string Title { get; } = Texts.EventTitle(entry);
    public string Detail { get; } = Texts.EventDetail(entry);
    public Visibility DetailVisibility => Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Time { get; } = entry.Time.ToLocalTime().ToString("G", CultureInfo.CurrentCulture);

    /// <summary>What a screen reader announces for the row.</summary>
    public override string ToString() => $"{Title}, {Detail}, {Time}";
}

public sealed partial class EventsPage : Page
{
    public EventsPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            App.Current.State.EventsChanged += Refresh;
            Refresh();
        };
        Unloaded += (_, _) => App.Current.State.EventsChanged -= Refresh;
    }

    private void Refresh()
    {
        var rows = App.Current.State.Events.AsEnumerable().Reverse().Select(e => new EventRow(e)).ToList();
        List.ItemsSource = rows;
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
