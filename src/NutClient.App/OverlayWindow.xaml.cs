using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NutClient.Core;
using Windows.Graphics;

namespace NutClient.App;

/// <summary>The card in the upper right corner while the PC runs on battery.</summary>
public sealed partial class OverlayWindow : Window
{
    private const double FullWidth = 340, Margin = 16;

    private readonly DispatcherQueueTimer _timer;
    private bool _compact, _shown, _moved;
    private int _ticks;
    private (int X, int Y)? _grab;

    public OverlayWindow()
    {
        InitializeComponent();
        Title = "NUT Client";
        var presenter = OverlappedPresenter.CreateForToolWindow();
        presenter.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: false);
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        this.MakeNonActivating();

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += (_, _) =>
        {
            Render();
            // Other topmost windows may have come to cover this one.
            if (++_ticks % 8 == 0) this.BringToTop();
        };
        Closed += (_, _) => _timer.Stop();
    }

    public void ShowOverlay()
    {
        Render();
        if (_shown) return;
        _shown = true;
        MoveToCorner();
        AppWindow.Show(activateWindow: false);
        this.BringToTop();
        // The scale and the text sizes are only final once the window is on its monitor.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, MoveToCorner);
        _timer.Start();
    }

    public void MoveToCorner()
    {
        _moved = false;
        UpdateSize();
    }

    private void Render()
    {
        var state = App.Current.State;
        if (state.PrimaryUps is not { } ups) return;
        var reading = new UpsReading(ups.Variables);
        var plan = state.Snapshot.Plan;

        var warnOnly = state.Config.WarnOnly;
        CloseButton.Visibility = warnOnly ? Visibility.Visible : Visibility.Collapsed;

        SetText(TitleText, Texts.Get(ups.ForcedShutdown ? "Status_Fsd" : ups.LowBattery ? "Status_Low"
            : warnOnly ? "OverlayTitleLaptop" : "OverlayTitle"));

        string label, time;
        if (plan.Initiated)
        {
            label = Texts.Get("Status_ShuttingDown");
            time = Texts.Countdown(0);
        }
        else if (state.SecondsUntilShutdown is { } seconds)
        {
            label = Texts.Get(state.Config.TestMode ? "OverlayShutdownTest" : plan.Estimated ? "OverlayShutdownAbout" : "OverlayShutdown");
            time = plan.Estimated ? Texts.Format("About", Texts.Duration(seconds)) : Texts.Countdown(seconds);
        }
        else if (reading.RuntimeSeconds is { } runtime)
        {
            label = Texts.Get("OverlayRuntime");
            time = Texts.Format("About", Texts.Duration(runtime));
        }
        else
        {
            label = Texts.Get("OverlayOnBatterySince");
            time = Texts.Countdown(ups.OnBatterySeconds ?? 0);
        }
        SetText(LabelText, label);
        SetText(TimeText, time);
        SetText(CompactText, time);

        ChargeBar.Visibility = reading.Charge is null ? Visibility.Collapsed : Visibility.Visible;
        ChargeBar.Value = reading.Charge ?? 0;
        var battery = ups.Connection == ConnectionState.Lost ? Texts.Get("OverlayNoData")
            : reading is { Charge: { } c, RuntimeSeconds: { } r } && !warnOnly ? Texts.Format("OverlayBattery", c / 100, Texts.Duration(r))
            : reading.Charge is { } only ? Texts.Format("TipCharge", only / 100)
            : "";
        SetText(BatteryText, battery);

        var critical = ups.LowBattery || ups.ForcedShutdown || plan.Initiated || state.SecondsUntilShutdown < 60;
        var brush = (Brush)Application.Current.Resources[critical ? "SystemFillColorCriticalBrush" : "SystemFillColorCautionBrush"];
        Icon.Foreground = CompactIcon.Foreground = brush;
        if (_shown) UpdateSize();
    }

    private static void SetText(Microsoft.UI.Xaml.Controls.TextBlock block, string text)
    {
        if (block.Text != text) block.Text = text;
    }

    /// <summary>Fits the window to its content and keeps the right edge in place.</summary>
    private void UpdateSize()
    {
        var scale = this.Scale();
        FullView.Width = FullWidth;
        FrameworkElement view = _compact ? CompactView : FullView;
        view.Measure(new Windows.Foundation.Size(FullWidth, double.PositiveInfinity));
        var size = view.DesiredSize;
        if (size.Width < 1 || size.Height < 1) return;

        var right = AppWindow.Position.X + AppWindow.Size.Width;
        if (this.FitClient((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale)) && _moved)
            AppWindow.Move(new PointInt32(right - AppWindow.Size.Width, AppWindow.Position.Y));
        if (_moved) return;

        var area = DisplayArea.Primary.WorkArea;
        var margin = (int)(Margin * scale);
        var corner = new PointInt32(area.X + area.Width - AppWindow.Size.Width - margin, area.Y + margin);
        if (AppWindow.Position != corner) AppWindow.Move(corner);
    }

    private void OnToggleClick(object sender, RoutedEventArgs e)
    {
        _compact = !_compact;
        FullView.Visibility = _compact ? Visibility.Collapsed : Visibility.Visible;
        CompactView.Visibility = _compact ? Visibility.Visible : Visibility.Collapsed;
        UpdateSize();
    }

    // Not from within the click: this closes the window.
    private void OnCloseClick(object sender, RoutedEventArgs e) => DispatcherQueue.TryEnqueue(App.Current.DismissOverlay);

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var (x, y) = WindowTools.CursorPosition();
        _grab = (x - AppWindow.Position.X, y - AppWindow.Position.Y);
        Root.CapturePointer(e.Pointer);
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_grab is not { } grab) return;
        var (x, y) = WindowTools.CursorPosition();
        _moved = true;
        AppWindow.Move(new PointInt32(x - grab.X, y - grab.Y));
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e) => _grab = null;
}
