using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace NutClient.Core;

/// <summary>The server answered with "ERR code".</summary>
public sealed class NutProtocolException(string code) : Exception($"NUT server: {code}")
{
    public string Code { get; } = code;
}

public sealed record NutUps(string Name, string Description);

/// <summary>A connection to upsd (RFC 9271).</summary>
public sealed class NutConnection : IAsyncDisposable
{
    private const int MaxLineLength = 16 * 1024;
    private const int MaxListLines = 10_000;

    private readonly TcpClient _tcp;
    private readonly TimeSpan _timeout;
    private readonly byte[] _buffer = new byte[8192];
    private Stream _stream;
    private int _pos, _len;

    public bool IsEncrypted => _stream is SslStream;

    private NutConnection(TcpClient tcp, TimeSpan timeout)
    {
        _tcp = tcp;
        _timeout = timeout;
        _stream = tcp.GetStream();
    }

    public static async Task<NutConnection> ConnectAsync(
        string host, int port, TlsMode tls, TimeSpan timeout, CancellationToken ct = default)
    {
        var tcp = new TcpClient();
        try
        {
            await WithTimeout(async t => { await tcp.ConnectAsync(host, port, t); return true; }, timeout, ct);
            tcp.NoDelay = true;
            var connection = new NutConnection(tcp, timeout);
            if (tls != TlsMode.Off) await connection.StartTlsAsync(host, tls, ct);
            return connection;
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    private async Task StartTlsAsync(string host, TlsMode mode, CancellationToken ct)
    {
        try
        {
            await CommandAsync("STARTTLS", ct);
        }
        catch (NutProtocolException) when (mode == TlsMode.Automatic)
        {
            return;
        }

        // Anything received before the handshake would be unauthenticated plain text.
        if (_pos != _len) throw new IOException("Unexpected data before the TLS handshake.");

        var ssl = new SslStream(_stream);
        _stream = ssl;
        var options = new SslClientAuthenticationOptions { TargetHost = host };
        if (mode != TlsMode.RequiredVerified)
            options.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        await WithTimeout(async t => { await ssl.AuthenticateAsClientAsync(options, t); return true; }, _timeout, ct);
    }

    /// <summary>Registers this PC with the server so that the primary waits for it during an FSD.</summary>
    public async Task LoginAsync(string ups, string user, string password, CancellationToken ct = default)
    {
        await CommandAsync($"USERNAME {Quote(user)}", ct);
        await CommandAsync($"PASSWORD {Quote(password)}", ct);
        await CommandAsync($"LOGIN {Quote(ups)}", ct);
    }

    public async Task<IReadOnlyList<NutUps>> ListUpsAsync(CancellationToken ct = default)
    {
        var rows = await ListAsync("UPS", ct);
        return [.. rows.Where(r => r.Count >= 2 && r[0] == "UPS").Select(r => new NutUps(r[1], r.Count > 2 ? r[2] : ""))];
    }

    public async Task<IReadOnlyDictionary<string, string>> ListVarsAsync(string ups, CancellationToken ct = default)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var r in await ListAsync($"VAR {Quote(ups)}", ct))
            if (r.Count >= 4 && r[0] == "VAR") result[r[2]] = r[3];
        return result;
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        await SendAsync("LOGOUT", ct);
        await ReadLineAsync(ct);
    }

    private async Task<string> CommandAsync(string command, CancellationToken ct)
    {
        await SendAsync(command, ct);
        var line = await ReadLineAsync(ct);
        ThrowIfError(line);
        if (!line.StartsWith("OK", StringComparison.Ordinal)) throw new IOException("Unexpected answer from the NUT server.");
        return line;
    }

    private async Task<List<IReadOnlyList<string>>> ListAsync(string what, CancellationToken ct)
    {
        await SendAsync($"LIST {what}", ct);
        var line = await ReadLineAsync(ct);
        ThrowIfError(line);
        if (!line.StartsWith("BEGIN LIST", StringComparison.Ordinal)) throw new IOException("Unexpected answer from the NUT server.");

        var rows = new List<IReadOnlyList<string>>();
        while (true)
        {
            line = await ReadLineAsync(ct);
            if (line.StartsWith("END LIST", StringComparison.Ordinal)) return rows;
            ThrowIfError(line);
            if (rows.Count >= MaxListLines) throw new IOException("The answer of the NUT server is too long.");
            rows.Add(Tokenize(line));
        }
    }

    private static void ThrowIfError(string line)
    {
        if (!line.StartsWith("ERR", StringComparison.Ordinal)) return;
        var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        throw new NutProtocolException(parts.Length > 1 ? parts[1] : "UNKNOWN");
    }

    private Task SendAsync(string line, CancellationToken ct) => WithTimeout(async t =>
    {
        await _stream.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), t);
        await _stream.FlushAsync(t);
        return true;
    }, _timeout, ct);

    private Task<string> ReadLineAsync(CancellationToken ct) => WithTimeout(async t =>
    {
        var line = new List<byte>(128);
        while (true)
        {
            if (_pos == _len)
            {
                _pos = 0;
                _len = await _stream.ReadAsync(_buffer, t);
                if (_len == 0) throw new EndOfStreamException("The NUT server closed the connection.");
            }
            var b = _buffer[_pos++];
            if (b == '\n') break;
            if (line.Count >= MaxLineLength) throw new IOException("The answer of the NUT server is too long.");
            if (b != '\r') line.Add(b);
        }
        return Encoding.UTF8.GetString([.. line]);
    }, _timeout, ct);

    private static async Task<T> WithTimeout<T>(Func<CancellationToken, Task<T>> action, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            return await action(cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The NUT server did not answer in time.");
        }
    }

    public static string Quote(string value)
    {
        if (value.Any(char.IsControl)) throw new ArgumentException("Control characters are not allowed.", nameof(value));
        return $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
    }

    /// <summary>Splits a line into words; double quotes group words and a backslash escapes the next character.</summary>
    public static IReadOnlyList<string> Tokenize(string line)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        bool quoted = false, started = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '\\' && i + 1 < line.Length)
            {
                current.Append(line[++i]);
                started = true;
            }
            else if (c == '"')
            {
                quoted = !quoted;
                started = true;
            }
            else if (c == ' ' && !quoted)
            {
                if (started) tokens.Add(current.ToString());
                current.Clear();
                started = false;
            }
            else
            {
                current.Append(c);
                started = true;
            }
        }
        if (started) tokens.Add(current.ToString());
        return tokens;
    }

    public async ValueTask DisposeAsync()
    {
        try { await _stream.DisposeAsync(); } catch (Exception e) when (e is IOException or SocketException) { }
        _tcp.Dispose();
    }
}
