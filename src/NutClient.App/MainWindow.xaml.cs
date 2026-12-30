using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NutClient.App.Pages;
using Windows.Graphics;

namespace NutClient.App;

public sealed partial class MainWindow : Window
{
    private const int WidthDip = 980, HeightDip = 740;

    public MainWindow()
    {
        InitializeComponent();
        Title = "NUT Client";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));

        var scale = this.Scale();
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        int width = Math.Min((int)(WidthDip * scale), area.Width), height = Math.Min((int)(HeightDip * scale), area.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(480 * scale);
            presenter.PreferredMinimumHeight = (int)(400 * scale);
        }
    }

    /// <summary>Shows the window and optionally a page: overview, values, events or settings.</summary>
    public void Open(string? page)
    {
        if (page == "settings") Navigation.SelectedItem = Navigation.SettingsItem;
        else if (page is not null || Navigation.SelectedItem is null)
            Navigation.SelectedItem = Navigation.MenuItems.OfType<NavigationViewItem>().First(i => (string)i.Tag == (page ?? "overview"));

        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
        this.ToForeground();
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = args.IsSettingsSelected ? typeof(SettingsPage) : (args.SelectedItem as NavigationViewItem)?.Tag switch
        {
            "values" => typeof(ValuesPage),
            "events" => typeof(EventsPage),
            _ => typeof(OverviewPage),
        };
        if (ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page, null, args.RecommendedNavigationTransitionInfo);
    }

    private void OnPaneToggleRequested(TitleBar sender, object args) => Navigation.IsPaneOpen = !Navigation.IsPaneOpen;
}
