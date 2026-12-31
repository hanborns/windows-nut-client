using System.Net.Sockets;
using System.Security.Authentication;
using NutClient.Core;

namespace NutClient.Service;

/// <summary>Keeps the connection to one UPS alive and polls it.</summary>
/// <param name="readOnly">Do not log in: the server would wait for this PC before it switches off the UPS.</param>
/// <param name="sync">Guards the state of all monitors.</param>
public sealed class UpsMonitor(
    UpsConfig config, bool readOnly, Func<TimeSpan> clock, object sync, Action<EventKind, string> report, Action changed)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PollOnline = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PollOnBattery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReportLossAfter = TimeSpan.FromSeconds(15);

    private bool _lossReported, _denialReported, _replaceReported;

    public UpsTracker Tracker { get; } = new(config.PowerValue);
    public ConnectionState Connection { get; private set; } = ConnectionState.Connecting;
    public ConnectionProblem Problem { get; private set; }
    public LoginState Login { get; private set; } = LoginState.NotConfigured;
    public bool Encrypted { get; private set; }

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await SessionAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                Lost(e switch
                {
                    TimeoutException => ConnectionProblem.Timeout,
                    AuthenticationException => ConnectionProblem.Tls,
                    NutProtocolException p => FromCode(p.Code),
                    SocketException or EndOfStreamException => ConnectionProblem.Unreachable,
                    IOException { InnerException: SocketException } => ConnectionProblem.Unreachable,
                    _ => ConnectionProblem.Protocol,
                });
            }
            try { await Task.Delay(PollOnBattery, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private static ConnectionProblem FromCode(string code) => code switch
    {
        "UNKNOWN-UPS" => ConnectionProblem.UnknownUps,
        "ACCESS-DENIED" => ConnectionProblem.AccessDenied,
        "DATA-STALE" => ConnectionProblem.DataStale,
        "DRIVER-NOT-CONNECTED" => ConnectionProblem.DriverNotConnected,
        _ => ConnectionProblem.Protocol,
    };

    private async Task SessionAsync(CancellationToken ct)
    {
        NutConnection connection;
        try
        {
            connection = await NutConnection.ConnectAsync(config.Host, config.Port, config.Tls, Timeout, ct);
        }
        catch (NutProtocolException)
        {
            // The only command during connect is STARTTLS.
            Lost(ConnectionProblem.TlsNotSupported);
            return;
        }

        await using (connection)
        {
            var login = await LoginAsync(connection, ct);
            lock (sync)
            {
                Encrypted = connection.IsEncrypted;
                Login = login;
                if (login == LoginState.Denied && !_denialReported) report(EventKind.LoginDenied, config.UpsName);
                _denialReported = login == LoginState.Denied;
            }

            try
            {
                while (true)
                {
                    try
                    {
                        Received(new UpsReading(await connection.ListVarsAsync(config.UpsName, ct)));
                    }
                    catch (NutProtocolException e)
                    {
                        // The server is there but has no data. Stay logged in and keep asking.
                        Lost(FromCode(e.Code));
                    }
                    await Task.Delay(Tracker.OnBatterySince is null ? PollOnline : PollOnBattery, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                using var brief = new CancellationTokenSource(500);
                try { await connection.LogoutAsync(brief.Token); }
                catch (Exception e) when (e is IOException or OperationCanceledException or TimeoutException) { }
                throw;
            }
        }
    }

    private async Task<LoginState> LoginAsync(NutConnection connection, CancellationToken ct)
    {
        if (readOnly) return LoginState.ReadOnly;
        if (config.Username.Length == 0) return LoginState.NotConfigured;
        try
        {
            await connection.LoginAsync(config.UpsName, config.Username, config.Password ?? "", ct);
            return LoginState.LoggedIn;
        }
        catch (NutProtocolException e) when (FromCode(e.Code) != ConnectionProblem.UnknownUps)
        {
            // Reading still works, so keep protecting the PC and warn instead of giving up.
            return LoginState.Denied;
        }
    }

    private void Received(UpsReading reading)
    {
        // Without a status nothing can be decided, so treat it like missing data.
        if (!reading.Variables.ContainsKey("ups.status"))
        {
            Lost(ConnectionProblem.DataStale);
            return;
        }

        lock (sync)
        {
            bool wasOnBattery = Tracker.OnBatterySince is not null,
                wasLow = Tracker.LowBatterySince is not null,
                wasForced = Tracker.ForcedShutdownSince is not null;
            Tracker.Update(reading, clock());
            Connection = ConnectionState.Connected;
            Problem = ConnectionProblem.None;

            if (_lossReported) report(EventKind.ConnectionRestored, config.UpsName);
            _lossReported = false;
            if (!wasOnBattery && Tracker.OnBatterySince is not null) report(EventKind.PowerLost, config.UpsName);
            if (wasOnBattery && Tracker.OnBatterySince is null) report(EventKind.PowerRestored, config.UpsName);
            if (!wasLow && Tracker.LowBatterySince is not null) report(EventKind.LowBattery, config.UpsName);
            if (!wasForced && Tracker.ForcedShutdownSince is not null) report(EventKind.ForcedShutdown, config.UpsName);
            if (reading.ReplaceBattery && !_replaceReported) report(EventKind.ReplaceBattery, config.UpsName);
            _replaceReported = reading.ReplaceBattery;
        }
        changed();
    }

    private void Lost(ConnectionProblem problem)
    {
        lock (sync)
        {
            var now = clock();
            Tracker.Disconnected(now);
            Problem = problem;
            Connection = ConnectionState.Lost;
            if (!_lossReported && now - Tracker.DisconnectedSince >= ReportLossAfter)
            {
                _lossReported = true;
                report(EventKind.ConnectionLost, config.UpsName);
            }
        }
        changed();
    }

    /// <summary>Call while holding the lock.</summary>
    public UpsSnapshot Snapshot(TimeSpan now) => new()
    {
        Id = config.Id,
        UpsName = config.UpsName,
        Host = config.Host,
        Connection = Connection,
        Problem = Problem,
        Login = Login,
        Encrypted = Encrypted,
        OnBattery = Tracker.OnBatterySince is not null,
        LowBattery = Tracker.LowBatterySince is not null,
        ForcedShutdown = Tracker.ForcedShutdownSince is not null,
        OnBatterySeconds = Tracker.OnBatterySince is { } since ? (now - since).TotalSeconds : null,
        Variables = Tracker.Reading?.Variables ?? new Dictionary<string, string>(),
    };
}
