using System.Net.Sockets;
using System.Security.Authentication;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NutClient.Core;
using Windows.System.Power;

namespace NutClient.App.Pages;

public sealed partial class SettingsPage : Page
{
    private bool _loading = true, _dirty, _saving;
    private List<string> _knownUps = [];
    private ClientConfig? _loaded;

    private void OnAboutClick(object sender, RoutedEventArgs e) => About.Open((string)((FrameworkElement)sender).Tag);

    public SettingsPage()
    {
        InitializeComponent();
        AboutExpander.Description = About.Copyright;
        RepositoryCard.Tag = RepositoryCard.Description = About.Repository;
        AuthorCard.Description = About.AuthorName;
        AuthorCard.Tag = About.AuthorPage;
        IssuesCard.Tag = About.Issues;
        LicenseCard.Tag = About.License;
        NoticesCard.Tag = About.Notices;
        NoticesCard.Visibility = File.Exists(About.PathOf(About.Notices)) ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) =>
        {
            App.Current.State.Changed += OnStateChanged;
            LoadConfig();
        };
        Unloaded += (_, _) => App.Current.State.Changed -= OnStateChanged;
    }

    private void OnStateChanged()
    {
        if (!_dirty && !_saving && !ReferenceEquals(_loaded, App.Current.State.Config)) LoadConfig();
        else UpdateState();
    }

    private void LoadConfig()
    {
        _loading = true;
        var config = _loaded = App.Current.State.Config;
        var ups = config.Ups.FirstOrDefault() ?? new UpsConfig();
        HostBox.Text = ups.Host;
        PortBox.Value = ups.Port;
        UserBox.Text = ups.Username;
        if (PasswordInput.Password.Length > 0) PasswordInput.Password = "";
        PasswordInput.PlaceholderText = ups.HasPassword ? Texts.Get("PasswordStored") : "";
        TlsBox.SelectedIndex = (int)ups.Tls;
        if (UpsBox.Text != ups.UpsName) UpsBox.Text = ups.UpsName;

        var s = config.Shutdown;
        ModeBox.SelectedIndex = (int)s.Mode;
        DebounceBox.Value = s.DebounceSeconds;
        DelayBox.Value = s.DelaySeconds;
        OffsetBox.Value = Math.Abs(s.FsdOffsetSeconds);
        DirectionBox.SelectedIndex = s.FsdOffsetSeconds > 0 ? 1 : 0;
        LostBox.Value = s.ConnectionLostSeconds;
        TestModeSwitch.IsOn = config.TestMode;
        LaptopSwitch.IsOn = LaptopCard.IsExpanded = config.LaptopMode;
        LaptopShutdownSwitch.IsOn = config.LaptopShutdown;

        _dirty = false;
        // TextChanged and friends arrive later than the assignment.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _loading = false;
            UpdateState();
        });
        UpdateState();
    }

    private void OnLaptopToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        LaptopCard.IsExpanded = LaptopSwitch.IsOn;
        Edited();
    }

    private void OnEdited(object sender, object e) => Edited();
    private void OnNumberEdited(NumberBox sender, NumberBoxValueChangedEventArgs e) => Edited();

    private void OnPasswordEdited(object sender, RoutedEventArgs e) => Edited();

    private void Edited()
    {
        if (_loading) return;
        // Controls also report changes made by LoadConfig, some of them late, so compare instead of trusting the event.
        var dirty = DiffersFromSaved();
        if (dirty) SaveResult.IsOpen = false;
        _dirty = dirty;
        UpdateState();
    }

    private void UpdateState()
    {
        if (DebounceCard is null || SaveButton is null) return; // still in InitializeComponent
        var mode = (ShutdownMode)Math.Max(0, ModeBox.SelectedIndex);
        static Visibility When(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;
        DebounceCard.Visibility = When(mode == ShutdownMode.Immediate);
        DelayCard.Visibility = When(mode == ShutdownMode.Delay);
        OffsetCard.Visibility = When(mode == ShutdownMode.FsdOffset);
        var after = DirectionBox.SelectedIndex == 1;
        OffsetHint.IsOpen = mode == ShutdownMode.FsdOffset;
        OffsetHint.Severity = after ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        OffsetHint.Message = Texts.Get(after ? "HintAfter" : "HintBefore");
        LaptopShutdownCard.IsEnabled = LaptopSwitch.IsOn;
        // Only a suggestion: a UPS on the USB port of a desktop PC looks like a battery, too.
        LaptopCard.Description = Texts.Get(!LaptopSwitch.IsOn && PowerManager.BatteryStatus != BatteryStatus.NotPresent
            ? "LaptopSuggestion" : "LaptopDescription");
        var shutsDown = !LaptopSwitch.IsOn || LaptopShutdownSwitch.IsOn;
        ModeCard.IsEnabled = DebounceCard.IsEnabled = DelayCard.IsEnabled = OffsetCard.IsEnabled = LostCard.IsEnabled =
            TestModeCard.IsEnabled = shutsDown;
        OffsetHint.IsOpen &= shutsDown;
        ModeCard.Description = Texts.Plan(ReadShutdown());

        var state = App.Current.State;
        Form.IsHitTestVisible = !_saving;
        SaveButton.IsEnabled = _dirty && !_saving && state.ServiceAvailable;
        DiscardButton.IsEnabled = _dirty && !_saving;
        VersionText.Text = Texts.Format("Version", state.Snapshot.ServiceVersion);
        if (!state.ServiceAvailable && state.Contacted) Show(SaveResult, InfoBarSeverity.Error, Texts.Get("Status_NoService"));
        else if (SaveResult.Severity == InfoBarSeverity.Error && SaveResult.Message == Texts.Get("Status_NoService")) SaveResult.IsOpen = false;
    }

    private static int Number(NumberBox box, int fallback) => double.IsNaN(box.Value) ? fallback : (int)Math.Round(box.Value);

    private ShutdownConfig ReadShutdown() => App.Current.State.Config.Shutdown with
    {
        Mode = (ShutdownMode)Math.Max(0, ModeBox.SelectedIndex),
        DebounceSeconds = Number(DebounceBox, 5),
        DelaySeconds = Number(DelayBox, 300),
        FsdOffsetSeconds = Number(OffsetBox, 0) * (DirectionBox.SelectedIndex == 1 ? 1 : -1),
        ConnectionLostSeconds = Number(LostBox, 30),
    };

    /// <summary>Edits the first UPS. Further ones, which only the configuration file can add so far, stay as they are.</summary>
    private ClientConfig ReadConfig()
    {
        var config = App.Current.State.Config;
        var ups = (config.Ups.FirstOrDefault() ?? new UpsConfig()) with
        {
            Host = HostBox.Text.Trim(),
            Port = Number(PortBox, 3493),
            Username = UserBox.Text.Trim(),
            // Empty means "keep the stored one"; without a user name a password is pointless and is removed.
            Password = UserBox.Text.Trim().Length == 0 ? "" : PasswordInput.Password.Length > 0 ? PasswordInput.Password : null,
            Tls = (TlsMode)Math.Max(0, TlsBox.SelectedIndex),
            UpsName = UpsBox.Text.Trim(),
        };
        return config with
        {
            Ups = [ups, .. config.Ups.Skip(1)],
            Shutdown = ReadShutdown(),
            TestMode = TestModeSwitch.IsOn,
            LaptopMode = LaptopSwitch.IsOn,
            LaptopShutdown = LaptopShutdownSwitch.IsOn,
        };
    }

    private bool DiffersFromSaved()
    {
        var saved = App.Current.State.Config;
        var edited = ReadConfig();
        return PasswordInput.Password.Length > 0
            || edited.Ups[0] with { Password = null } != (saved.Ups.FirstOrDefault() ?? new UpsConfig())
            || edited.Shutdown != saved.Shutdown
            || edited.TestMode != saved.TestMode
            || edited.LaptopMode != saved.LaptopMode
            || edited.LaptopShutdown != saved.LaptopShutdown;
    }

    private void OnUpsEdited(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs e)
    {
        if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput) SuggestUps(sender.Text);
        Edited();
    }

    private void OnUpsFocused(object sender, RoutedEventArgs e)
    {
        if (_knownUps.Count == 0) return;
        SuggestUps("");
        UpsBox.IsSuggestionListOpen = true;
    }

    private void SuggestUps(string text) =>
        UpsBox.ItemsSource = _knownUps.Where(n => n.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();

    private static void Show(InfoBar bar, InfoBarSeverity severity, string message)
    {
        bar.Severity = severity;
        bar.Message = message;
        bar.IsOpen = true;
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        var ups = ReadConfig().Ups[0];
        if (!ClientConfig.IsValidHost(ups.Host))
        {
            Show(TestResult, InfoBarSeverity.Error, Texts.Get("InvalidHost"));
            return;
        }
        TestButton.IsEnabled = false;
        TestProgress.IsActive = true;
        TestResult.IsOpen = false;
        try
        {
            var (severity, message) = await TestAsync(ups);
            Show(TestResult, severity, message);
        }
        finally
        {
            TestButton.IsEnabled = true;
            TestProgress.IsActive = false;
        }
    }

    /// <summary>Runs in the app with the rights of the user, so the service never connects anywhere unapproved.</summary>
    private async Task<(InfoBarSeverity, string)> TestAsync(UpsConfig ups)
    {
        NutConnection connection;
        try
        {
            connection = await NutConnection.ConnectAsync(ups.Host, ups.Port, ups.Tls, TimeSpan.FromSeconds(5));
        }
        catch (NutProtocolException)
        {
            return (InfoBarSeverity.Error, Texts.Problem(ConnectionProblem.TlsNotSupported));
        }
        catch (Exception e) when (e is SocketException or IOException or TimeoutException or AuthenticationException)
        {
            return (InfoBarSeverity.Error, Texts.Problem(e switch
            {
                TimeoutException => ConnectionProblem.Timeout,
                AuthenticationException => ConnectionProblem.Tls,
                _ => ConnectionProblem.Unreachable,
            }));
        }

        await using (connection)
        {
            try
            {
                _knownUps = [.. (await connection.ListUpsAsync()).Select(u => u.Name)];
                if (ups.UpsName.Length == 0 && _knownUps.Count == 1) UpsBox.Text = _knownUps[0];
                var name = UpsBox.Text.Trim();
                var found = string.Join(", ", _knownUps);
                if (!_knownUps.Contains(name)) return (InfoBarSeverity.Warning, Texts.Format("TestChooseUps", found));

                if (ups.Username.Length > 0)
                {
                    // The app does not know a stored password; the service reports a rejected login by itself.
                    if (ups.Password is null && ups.HasPassword) return (InfoBarSeverity.Success, Texts.Format("TestOkNoLogin", found));
                    try
                    {
                        await connection.LoginAsync(name, ups.Username, ups.Password ?? "");
                    }
                    catch (NutProtocolException)
                    {
                        return (InfoBarSeverity.Error, Texts.Get("TestLoginDenied"));
                    }
                }
                await connection.LogoutAsync();
                return (InfoBarSeverity.Success, Texts.Format("TestOk", found));
            }
            catch (NutProtocolException e)
            {
                return (InfoBarSeverity.Error, e.Message);
            }
            catch (Exception e) when (e is IOException or TimeoutException)
            {
                return (InfoBarSeverity.Error, Texts.Problem(ConnectionProblem.Protocol));
            }
        }
    }

    private void OnDiscardClick(object sender, RoutedEventArgs e)
    {
        SaveResult.IsOpen = false;
        LoadConfig();
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var config = ReadConfig();
        var error = !ClientConfig.IsValidHost(config.Ups[0].Host) ? "InvalidHost"
            : !ClientConfig.IsValidUpsName(config.Ups[0].UpsName) ? "InvalidUps"
            : config.Validate() is not null ? "SaveInvalid" : null;
        if (error is not null)
        {
            Show(SaveResult, InfoBarSeverity.Error, Texts.Get(error));
            return;
        }

        _saving = true;
        UpdateState();
        var outcome = await ConfigSaver.SaveAsync(config);
        _saving = false;
        if (outcome == SaveOutcome.Saved)
        {
            _dirty = false;
            PasswordInput.Password = "";
            if (!ReferenceEquals(_loaded, App.Current.State.Config)) LoadConfig();
        }
        UpdateState();
        // The new configuration arrives from the service a moment later and refreshes the form.
        Show(SaveResult, outcome switch
        {
            SaveOutcome.Saved => InfoBarSeverity.Success,
            SaveOutcome.Cancelled => InfoBarSeverity.Informational,
            _ => InfoBarSeverity.Error,
        }, Texts.Get($"Save_{outcome}"));
    }
}
