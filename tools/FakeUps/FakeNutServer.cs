using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace FakeUps;

/// <summary>Small upsd stand-in with one UPS, for tests and for trying out the app.</summary>
public sealed class FakeNutServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly ConcurrentDictionary<TcpClient, bool> _clients = new();
    private readonly CancellationTokenSource _cts = new();

    public FakeNutServer(int port = 0, string ups = "ups")
    {
        UpsName = ups;
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptAsync();
    }

    public int Port { get; }
    public string UpsName { get; }
    public string User { get; init; } = "monuser";
    public string Password { get; init; } = "se\"cr\\et";
    public X509Certificate2? Certificate { get; init; }
    public ConcurrentDictionary<string, string> Variables { get; } = new(new Dictionary<string, string>
    {
        ["ups.status"] = "OL",
        ["ups.mfr"] = "Example",
        ["ups.model"] = "Back \"Power\" 1500",
        ["ups.serial"] = "A1B2C3",
        ["ups.load"] = "23",
        ["ups.realpower.nominal"] = "865",
        ["battery.charge"] = "100",
        ["battery.charge.low"] = "10",
        ["battery.runtime"] = "2400",
        ["battery.runtime.low"] = "120",
        ["battery.voltage"] = "27.3",
        ["input.voltage"] = "231.0",
        ["output.voltage"] = "230.0",
    });

    /// <summary>Set to e.g. DATA-STALE to answer every variable request with an error.</summary>
    public string? Error { get; set; }
    public int Logins => _clients.Values.Count(v => v);

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                _clients[client] = false;
                _ = ServeAsync(client);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            Stream stream = client.GetStream();
            var reader = new StreamReader(stream, new UTF8Encoding(false));
            string? user = null, password = null;
            while (await reader.ReadLineAsync(_cts.Token) is { } line)
            {
                async Task Reply(string text) => await stream.WriteAsync(Encoding.UTF8.GetBytes(text + "\n"), _cts.Token);

                if (line == "STARTTLS")
                {
                    if (Certificate is null) { await Reply("ERR FEATURE-NOT-CONFIGURED"); continue; }
                    await Reply("OK STARTTLS");
                    var ssl = new SslStream(stream);
                    await ssl.AuthenticateAsServerAsync(Certificate);
                    stream = ssl;
                    reader = new StreamReader(stream, new UTF8Encoding(false));
                }
                else if (line.StartsWith("USERNAME ")) { user = line[9..]; await Reply("OK"); }
                else if (line.StartsWith("PASSWORD ")) { password = line[9..]; await Reply("OK"); }
                else if (line == $"LOGIN \"{UpsName}\"")
                {
                    var ok = user == Quote(User) && password == Quote(Password);
                    _clients[client] = ok;
                    await Reply(ok ? "OK" : "ERR ACCESS-DENIED");
                }
                else if (line == "LIST UPS") await Reply($"BEGIN LIST UPS\nUPS {UpsName} \"Fake UPS\"\nEND LIST UPS");
                else if (line.StartsWith("LIST VAR ") && line != $"LIST VAR \"{UpsName}\"") await Reply("ERR UNKNOWN-UPS");
                else if (line.StartsWith("LIST VAR ") && Error is not null) await Reply($"ERR {Error}");
                else if (line.StartsWith("LIST VAR "))
                    await Reply($"BEGIN LIST VAR {UpsName}\n"
                        + string.Concat(Variables.OrderBy(v => v.Key).Select(v => $"VAR {UpsName} {v.Key} {Quote(v.Value)}\n"))
                        + $"END LIST VAR {UpsName}");
                else if (line == "LOGOUT") { await Reply("OK Goodbye"); return; }
                else await Reply("ERR UNKNOWN-COMMAND");
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            _clients.TryRemove(client, out _);
            client.Dispose();
        }
    }

    private static string Quote(string s) => $"\"{s.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Dispose();
        foreach (var c in _clients.Keys) c.Dispose();
    }
}
