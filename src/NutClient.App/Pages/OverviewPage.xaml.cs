using System.ComponentModel;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NutClient.Core;

namespace NutClient.App.Pages;

/// <summary>One figure on the overview.</summary>
public sealed partial class Tile(string label, bool hasBar) : INotifyPropertyChanged
{
    public string Label { get; } = label;
    public Visibility BarVisibility { get; } = hasBar ? Visibility.Visible : Visibility.Collapsed;
    public string Value { get; private set; } = "–";
    public double Percent { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Set(string? value, double percent = 0)
    {
        value ??= "–";
        if (value == Value && percent == Percent) return;
        Value = value;
        Percent = Math.Clamp(percent, 0, 100);
        PropertyChanged?.Invoke(this, new(nameof(Value)));
        PropertyChanged?.Invoke(this, new(nameof(Percent)));
    }
}

public sealed partial class OverviewPage : Page
{
    private readonly Tile _charge = new(Texts.Get("TileCharge"), true);
    private readonly Tile _runtime = new(Texts.Get("TileRuntime"), false);
    private readonly Tile _load = new(Texts.Get("TileLoad"), true);
    private readonly Tile _power = new(Texts.Get("TilePower"), true);
    private readonly Tile _input = new(Texts.Get("TileInput"), false);
    private readonly Tile _output = new(Texts.Get("TileOutput"), false);
    private readonly Tile _battery = new(Texts.Get("TileBattery"), false);
    private string? _selectedId;

    public OverviewPage()
    {
        InitializeComponent();
        Tiles.ItemsSource = new[] { _charge, _runtime, _load, _power, _input, _output, _battery };
        Loaded += (_, _) =>
        {
            App.Current.State.Changed += Refresh;
            Refresh();
        };
        Unloaded += (_, _) => App.Current.State.Changed -= Refresh;
    }

    private void Refresh()
    {
        var state = App.Current.State;
        Open(ServiceBar, state.Contacted && !state.ServiceAvailable);
        Open(SetupBar, state.ServiceAvailable && !state.Configured);
        Open(TestModeBar, state.ServiceAvailable && state.Configured && state.Config is { TestMode: true, WarnOnly: false });

        UpdatePicker(state);
        var ups = state.Snapshot.Ups.FirstOrDefault(u => u.Id == _selectedId) ?? state.PrimaryUps;
        var visible = state.ServiceAvailable && state.Configured && ups is not null;
        Body.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Open(LoginBar, visible && ups!.Login == LoginState.Denied);
        Open(ProblemBar, visible && ups!.Connection == ConnectionState.Lost);
        if (!visible) return;

        if (ProblemBar.IsOpen) ProblemBar.Message = Texts.Problem(ups!.Problem);

        var reading = new UpsReading(ups!.Variables);
        var (glyph, brush) = ups switch
        {
            { ForcedShutdown: true } or { LowBattery: true } => ("\uE7BA", "SystemFillColorCriticalBrush"),
            { OnBattery: true } => ("\uE945", "SystemFillColorCautionBrush"),
            { Connection: ConnectionState.Connected } => ("\uE73E", "SystemFillColorSuccessBrush"),
            _ => ("\uE9CE", "SystemFillColorNeutralBrush"),
        };
        StatusIcon.Glyph = glyph;
        StatusIcon.Foreground = (Brush)Application.Current.Resources[brush];
        SetText(StatusText, state.Snapshot.Plan.Initiated ? Texts.Get("Status_ShuttingDown") : Texts.Status(ups));
        SetText(StatusDetail, Detail(state, ups));

        _charge.Set(Number(reading.Charge, "0", "%"), reading.Charge ?? 0);
        _runtime.Set(reading.RuntimeSeconds is { } r ? Texts.Duration(r) : null);
        _load.Set(Number(reading.Number("ups.load"), "0", "%"), reading.Number("ups.load") ?? 0);
        var power = reading.Power;
        var watts = Number(power?.Value, "0", power?.Unit ?? "");
        _power.Set(power is { Calculated: true } ? Texts.Format("CalculatedValue", watts!) : watts, power?.Percent ?? 0);
        _input.Set(Number(reading.Number("input.voltage"), "0.#", "V"));
        _output.Set(Number(reading.Number("output.voltage"), "0.#", "V"));
        _battery.Set(Number(reading.Number("battery.voltage"), "0.#", "V"));

        SetText(PlanText, Texts.Plan(state.Config));

        string? Variable(params string[] names) => names.Select(n => ups.Variables.GetValueOrDefault(n)?.Trim()).FirstOrDefault(v => !string.IsNullOrEmpty(v));
        var device = string.Join(" ", new[] { Variable("ups.mfr", "device.mfr"), Variable("ups.model", "device.model") }.Where(v => v is not null));
        if (Variable("ups.serial", "device.serial") is { } serial) device += (device.Length > 0 ? " · " : "") + Texts.Format("Serial", serial);
        SetText(DeviceText, device.Length > 0 ? device : ups.UpsName);
        SetText(ServerText, $"{ups.UpsName}@{ups.Host} · {Texts.Get(ups.Encrypted ? "Encrypted" : "NotEncrypted")} · {Texts.Get($"Login_{ups.Login}")}");
    }

    /// <summary>A closed InfoBar would still take up the spacing of the panel.</summary>
    private static void Open(InfoBar bar, bool open)
    {
        bar.IsOpen = open;
        bar.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdatePicker(AppState state)
    {
        var all = state.Snapshot.Ups;
        UpsPicker.Visibility = all.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (all.Count < 2 || UpsPicker.Items.Count == all.Count) return;
        UpsPicker.Items.Clear();
        foreach (var u in all) UpsPicker.Items.Add(new ComboBoxItem { Content = $"{u.UpsName}@{u.Host}", Tag = u.Id });
        UpsPicker.SelectedIndex = 0;
    }

    private void OnUpsSelected(object sender, SelectionChangedEventArgs e)
    {
        if ((UpsPicker.SelectedItem as ComboBoxItem)?.Tag is not string id) return;
        _selectedId = id;
        Refresh();
    }

    private static string Detail(AppState state, UpsSnapshot ups)
    {
        var parts = new List<string>();
        if (ups.OnBatterySeconds is { } since) parts.Add(Texts.Format("OnBatteryFor", Texts.Duration(since)));
        var plan = state.Snapshot.Plan;
        if (state.SecondsUntilShutdown is { } left && !plan.Initiated)
            parts.Add(Texts.Format(plan.Estimated ? "ShutdownInAbout" : "ShutdownIn",
                plan.Estimated ? Texts.Duration(left) : Texts.Countdown(left)));
        if (parts.Count == 0 && ups.Connection == ConnectionState.Connected) parts.Add(Texts.Get("AllGood"));
        return string.Join(" · ", parts);
    }

    private static string? Number(double? value, string format, string unit) =>
        value is { } v ? $"{v.ToString(format, CultureInfo.CurrentCulture)}\u00A0{unit}" : null;

    private static void SetText(TextBlock block, string text)
    {
        if (block.Text != text) block.Text = text;
    }

    private void OnSetupClick(object sender, RoutedEventArgs e) => App.Current.ShowMainWindow("settings");
}
