using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using NutClient.Core;

namespace NutClient.App;

public sealed partial class App : Application
{
    private readonly bool _startHidden;
    private TrayIcon? _tray;
    private OverlayWindow? _overlay;
    private MainWindow? _window;
    private int _dismissedLevel;

    public App(bool startHidden, string? theme)
    {
        _startHidden = startHidden;
        InitializeComponent();
        if (Enum.TryParse<ApplicationTheme>(theme, ignoreCase: true, out var requested)) RequestedTheme = requested;
        // The tray icon keeps the app alive without any window.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        State = new AppState(DispatcherQueue.GetForCurrentThread(), Program.PipeName);
    }

    public static new App Current => (App)Application.Current;

    public AppState State { get; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _tray = new TrayIcon();
        _tray.OpenRequested += () => ShowMainWindow();
        _tray.SettingsRequested += () => ShowMainWindow("settings");
        _tray.ExitRequested += Quit;
        _tray.DisplayChanged += () => _overlay?.MoveToCorner();
        Notifier.Initialize(_tray, () => _tray.Dispatcher.TryEnqueue(() => ShowMainWindow()));

        State.Changed += OnStateChanged;
        State.EventReceived += Notifier.Show;
        State.Start();
        OnStateChanged();
        if (!_startHidden) ShowMainWindow();
    }

    private void OnStateChanged()
    {
        _tray?.Update(State);
        if (!State.OutageActive) _dismissedLevel = 0;
        // Only a PC that does not shut down may hide the card, and it returns when things get worse.
        if (State.OutageActive && !(State.Config.WarnOnly && (State.OutageStale || State.OutageLevel <= _dismissedLevel)))
        {
            _overlay ??= new OverlayWindow();
            _overlay.ShowOverlay();
        }
        else if (_overlay is not null)
        {
            _overlay.Close();
            _overlay = null;
        }
    }

    public void DismissOverlay()
    {
        _dismissedLevel = State.OutageLevel;
        OnStateChanged();
    }

    public void ShowMainWindow(string? page = null)
    {
        if (_window is null)
        {
            _window = new MainWindow();
            _window.Closed += (_, _) => _window = null;
        }
        _window.Open(page);
    }

    private void Quit()
    {
        _overlay?.Close();
        _window?.Close();
        _tray?.Dispose();
        Notifier.Shutdown();
        Exit();
    }
}
