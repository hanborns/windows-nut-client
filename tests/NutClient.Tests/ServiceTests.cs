using System.IO.Pipelines;
using System.IO.Pipes;
using System.Security.Principal;
using FakeUps;
using Microsoft.Extensions.Logging.Abstractions;
using NutClient.Core;
using NutClient.Service;

namespace NutClient.Tests;

public sealed class ServiceTests : IDisposable
{
    private sealed class CountingShutdown : IShutdownAction
    {
        public int Count;
        public bool ShutDown() { Interlocked.Increment(ref Count); return true; }
    }

    private readonly ServiceOptions _options = new()
    {
        DataDirectory = Path.Combine(Path.GetTempPath(), "nutclient-" + Guid.NewGuid().ToString("N")),
        ProtectDataDirectory = false,
        PipeName = "nutclient-" + Guid.NewGuid().ToString("N"),
    };
    private readonly FakeNutServer _ups = new();
    private readonly CountingShutdown _shutdown = new();
    private readonly DataDirectory _directory;
    private readonly ConfigStore _store;
    private readonly EventStore _events;
    private readonly Supervisor _supervisor;

    public ServiceTests()
    {
        _directory = new DataDirectory(_options, NullLogger<DataDirectory>.Instance);
        _store = new ConfigStore(_directory, NullLogger<ConfigStore>.Instance);
        _events = new EventStore(_directory, NullLogger<EventStore>.Instance);
        _supervisor = new Supervisor(_store, _events, _shutdown, NullLogger<Supervisor>.Instance);
    }

    public void Dispose()
    {
        _supervisor.StopAsync(default).Wait();
        _ups.Dispose();
        Directory.Delete(_options.DataDirectory, true);
    }

    private ClientConfig Config(ShutdownConfig shutdown, bool test = false) => new()
    {
        Ups = [new UpsConfig { Host = "127.0.0.1", Port = _ups.Port, UpsName = "ups", Username = _ups.User, Password = _ups.Password }],
        Shutdown = shutdown,
        TestMode = test,
    };

    private static async Task Until(Func<bool> condition, int seconds = 15)
    {
        for (var i = 0; i < seconds * 20; i++)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        Assert.Fail("Timed out");
    }

    private bool Happened(EventKind kind) => _events.Recent.Any(e => e.Kind == kind);

    [Fact]
    public async Task Shuts_down_on_battery_and_only_once()
    {
        _store.Save(Config(new() { Mode = ShutdownMode.Immediate, DebounceSeconds = 1 }));
        await _supervisor.StartAsync(default);
        await Until(() => _supervisor.Snapshot().Ups is [{ Login: LoginState.LoggedIn }]);
        Assert.Equal(1, _ups.Logins);
        Assert.Equal(0, _shutdown.Count);
        _ups.Variables["ups.status"] = "OB";
        await Until(() => _shutdown.Count > 0);
        await Task.Delay(1500);
        Assert.Equal(1, _shutdown.Count);
        Assert.True(Happened(EventKind.PowerLost) && Happened(EventKind.ShutdownStarted));
        Assert.True(_supervisor.Snapshot().Plan.Initiated);
        Assert.Equal(1, _ups.Logins);
    }

    [Fact]
    public async Task Test_mode_only_logs()
    {
        _ups.Variables["ups.status"] = "FSD OB LB";
        _store.Save(Config(new(), test: true));
        await _supervisor.StartAsync(default);
        await Until(() => Happened(EventKind.ShutdownSimulated));
        await Task.Delay(1200);
        Assert.Single(_events.Recent, e => e.Kind == EventKind.ShutdownSimulated);
        Assert.Equal(0, _shutdown.Count);
    }

    [Theory]
    [InlineData(ShutdownMode.Immediate)]
    [InlineData(ShutdownMode.Fsd)]
    public async Task Laptop_mode_only_warns(ShutdownMode mode)
    {
        _ups.Variables["ups.status"] = "FSD OB LB";
        var shutdown = new ShutdownConfig { Mode = mode, DebounceSeconds = 0, ConnectionLostSeconds = 5 };
        _store.Save(Config(shutdown) with { LaptopMode = true });
        await _supervisor.StartAsync(default);
        await Until(() => Happened(EventKind.PowerLost) && Happened(EventKind.ForcedShutdown));
        Assert.Equal(LoginState.ReadOnly, _supervisor.Snapshot().Ups[0].Login);
        Assert.Equal(0, _ups.Logins);

        // Losing the server while on battery must not shut it down either.
        _ups.Dispose();
        await Until(() => Happened(EventKind.ConnectionLost), 30);
        Assert.Null(_supervisor.Snapshot().Plan.SecondsLeft);
        Assert.Equal(0, _shutdown.Count);
        Assert.False(Happened(EventKind.ShutdownStarted) || Happened(EventKind.ShutdownSimulated));
    }

    [Fact]
    public async Task Laptop_shuts_down_when_asked_to()
    {
        _ups.Variables["ups.status"] = "FSD OB LB";
        _store.Save(Config(new()) with { LaptopMode = true, LaptopShutdown = true });
        await _supervisor.StartAsync(default);
        await Until(() => _shutdown.Count == 1);
        Assert.Equal(LoginState.LoggedIn, _supervisor.Snapshot().Ups[0].Login);
    }

    [Fact]
    public void Laptop_settings_are_stored()
    {
        _store.Save(Config(new()) with { LaptopMode = true, LaptopShutdown = true });
        var config = new ConfigStore(_directory, NullLogger<ConfigStore>.Instance).Current;
        Assert.True(config is { LaptopMode: true, LaptopShutdown: true, WarnOnly: false });
        Assert.DoesNotContain("WarnOnly", File.ReadAllText(_directory.PathOf("config.json")));
    }

    [Fact]
    public async Task Wrong_password_keeps_monitoring()
    {
        var config = Config(new());
        _store.Save(config with { Ups = [config.Ups[0] with { Password = "wrong" }] });
        await _supervisor.StartAsync(default);
        await Until(() => _supervisor.Snapshot().Ups is [{ Connection: ConnectionState.Connected, Login: LoginState.Denied }]);
        Assert.True(Happened(EventKind.LoginDenied));
    }

    [Fact]
    public async Task Server_dying_on_battery_shuts_down()
    {
        _ups.Variables["ups.status"] = "OB";
        _ups.Variables["battery.runtime"] = "9999";
        _store.Save(Config(new() { Mode = ShutdownMode.Fsd, ConnectionLostSeconds = 5 }));
        await _supervisor.StartAsync(default);
        await Until(() => _supervisor.Snapshot().Ups is [{ OnBattery: true }]);
        _ups.Dispose();
        await Until(() => _shutdown.Count == 1, 25);
        Assert.Equal(ShutdownReason.ConnectionLost, _events.Recent.Last(e => e.Kind == EventKind.ShutdownStarted).Reason);
    }

    [Fact]
    public void Password_is_encrypted_kept_and_removable()
    {
        _store.Save(Config(new()));
        Assert.DoesNotContain("cr\\", File.ReadAllText(_directory.PathOf("config.json")));
        var published = ConfigStore.WithoutPasswords(_store.Current);
        Assert.Null(published.Ups[0].Password);
        Assert.True(published.Ups[0].HasPassword);

        _store.Save(published);
        Assert.Equal(_ups.Password, new ConfigStore(_directory, NullLogger<ConfigStore>.Instance).Current.Ups[0].Password);

        _store.Save(published with { Ups = [published.Ups[0] with { Password = "" }] });
        Assert.False(ConfigStore.WithoutPasswords(_store.Current).Ups[0].HasPassword);
    }

    [Fact]
    public void Missing_fields_get_their_defaults()
    {
        File.WriteAllText(_directory.PathOf("config.json"),
            """{ "Config": { "Ups": [ { "Host": "nas", "UpsName": "ups" } ], "Shutdown": { "Mode": "Delay" } } }""");
        var config = new ConfigStore(_directory, NullLogger<ConfigStore>.Instance).Current;
        Assert.Equal(new ShutdownConfig { Mode = ShutdownMode.Delay }, config.Shutdown);
        Assert.Equal(new UpsConfig { Host = "nas", UpsName = "ups" }, config.Ups[0]);
        Assert.Equal(1, config.MinSupplies);
    }

    [Fact]
    public async Task Pipe_reports_state_and_checks_rights()
    {
        _store.Save(Config(new()));
        await _supervisor.StartAsync(default);
        var server = new PipeServer(_options, _supervisor, _store, _events, NullLogger<PipeServer>.Instance);
        await server.StartAsync(default);
        try
        {
            using var pipe = new NamedPipeClientStream(".", _options.PipeName, PipeAccessRights.ReadWrite,
                System.IO.Pipes.PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
            await pipe.ConnectAsync(5000);
            var reader = PipeReader.Create(pipe);
            using var cts = new CancellationTokenSource(10_000);
            var first = await Ipc.ReadAsync(reader, cts.Token);
            Assert.Null(first!.Config!.Ups[0].Password);

            await Ipc.WriteAsync(pipe, new IpcMessage { Save = Config(new() { DelaySeconds = 42 }) }, cts.Token);
            SaveResult? saved = null;
            var sawSnapshot = false;
            while (saved is null || !sawSnapshot)
            {
                var m = await Ipc.ReadAsync(reader, cts.Token);
                saved ??= m!.Saved;
                sawSnapshot |= m!.Snapshot is not null;
            }
            using var me = WindowsIdentity.GetCurrent();
            var admin = new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);
            Assert.Equal(admin ? SaveResult.Ok : SaveResult.AccessDenied, saved);
            Assert.Equal(admin ? 42 : 300, _store.Current.Shutdown.DelaySeconds);
        }
        finally
        {
            await server.StopAsync(default);
        }
    }

    [Fact]
    public void Events_survive_a_cut_off_line()
    {
        _events.Add(EventKind.PowerLost, "ups");
        File.AppendAllText(_directory.PathOf("events.jsonl"), "{\"Time\":\"20\n");
        _events.Add(EventKind.PowerRestored, "ups");
        var reloaded = new EventStore(_directory, NullLogger<EventStore>.Instance).Recent;
        Assert.Equal([EventKind.PowerLost, EventKind.PowerRestored], reloaded.Select(e => e.Kind));
    }
}
