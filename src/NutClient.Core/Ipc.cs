using System.Buffers;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NutClient.Core;

public enum ConnectionState { Connecting, Connected, Lost }

public enum ConnectionProblem
{
    None,
    Unreachable,
    Timeout,
    Tls,
    TlsNotSupported,
    UnknownUps,
    AccessDenied,
    DataStale,
    DriverNotConnected,
    Protocol,
}

public enum LoginState
{
    NotConfigured,
    LoggedIn,
    Denied,
    /// <summary>Deliberately not logged in, because this PC only warns and the server need not wait for it.</summary>
    ReadOnly,
}

public sealed record UpsSnapshot
{
    public string Id { get; init; } = "";
    public string UpsName { get; init; } = "";
    public string Host { get; init; } = "";
    public ConnectionState Connection { get; init; }
    public ConnectionProblem Problem { get; init; }
    public LoginState Login { get; init; }
    public bool Encrypted { get; init; }
    public bool OnBattery { get; init; }
    public bool LowBattery { get; init; }
    public bool ForcedShutdown { get; init; }
    public double? OnBatterySeconds { get; init; }
    public IReadOnlyDictionary<string, string> Variables { get; init; } = new Dictionary<string, string>();
}

public sealed record PlanSnapshot
{
    public double? SecondsLeft { get; init; }
    public ShutdownReason Reason { get; init; }
    public bool Estimated { get; init; }
    public bool Binding { get; init; }
    public bool Initiated { get; init; }
}

public sealed record ServiceSnapshot
{
    public string ServiceVersion { get; init; } = "";
    public IReadOnlyList<UpsSnapshot> Ups { get; init; } = [];
    public PlanSnapshot Plan { get; init; } = new();
}

public enum EventKind
{
    ServiceStarted,
    ConfigurationChanged,
    PowerLost,
    PowerRestored,
    LowBattery,
    ForcedShutdown,
    ConnectionLost,
    ConnectionRestored,
    LoginDenied,
    ReplaceBattery,
    ShutdownStarted,
    ShutdownSimulated,
    ShutdownFailed,
}

public sealed record EventEntry(DateTimeOffset Time, EventKind Kind, string? Ups = null, ShutdownReason Reason = ShutdownReason.None);

public enum SaveResult { Ok, AccessDenied, Invalid, Failed }

/// <summary>One line of JSON on the pipe. Exactly one property is set.</summary>
public sealed record IpcMessage
{
    // Service -> app
    public ServiceSnapshot? Snapshot { get; init; }
    public ClientConfig? Config { get; init; }
    public IReadOnlyList<EventEntry>? History { get; init; }
    public EventEntry? Event { get; init; }
    public SaveResult? Saved { get; init; }

    // App -> service, administrators only
    public ClientConfig? Save { get; init; }
}

[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UseStringEnumConverter = true)]
[JsonSerializable(typeof(IpcMessage))]
[JsonSerializable(typeof(ClientConfig))]
[JsonSerializable(typeof(EventEntry))]
public sealed partial class NutJson : JsonSerializerContext;

public static class Ipc
{
    public const string PipeName = "NutClient.Service";
    public const string ServiceName = "NutClient";
    public const int MaxMessageBytes = 1024 * 1024;

    public static async Task WriteAsync(Stream stream, IpcMessage message, CancellationToken ct)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message, NutJson.Default.IpcMessage);
        var line = new byte[json.Length + 1];
        json.CopyTo(line, 0);
        line[^1] = (byte)'\n';
        await stream.WriteAsync(line, ct);
        await stream.FlushAsync(ct);
    }

    /// <summary>Returns null at the end of the stream.</summary>
    public static async Task<IpcMessage?> ReadAsync(PipeReader reader, CancellationToken ct, int maxBytes = MaxMessageBytes)
    {
        while (true)
        {
            var result = await reader.ReadAsync(ct);
            var buffer = result.Buffer;
            if (buffer.PositionOf((byte)'\n') is { } end)
            {
                var message = JsonSerializer.Deserialize(buffer.Slice(0, end).ToArray(), NutJson.Default.IpcMessage);
                reader.AdvanceTo(buffer.GetPosition(1, end));
                return message ?? throw new JsonException("Empty message.");
            }
            if (result.IsCompleted) return null;
            if (buffer.Length > maxBytes) throw new InvalidDataException("Message too long.");
            reader.AdvanceTo(buffer.Start, buffer.End);
        }
    }
}
