using System.Text.Json;
using NutClient.Core;

namespace NutClient.Service;

/// <summary>The most recent events, one JSON object per line.</summary>
public sealed class EventStore
{
    public const int Limit = 500;
    private readonly string _path;
    private readonly ILogger<EventStore> _log;
    private readonly List<EventEntry> _events = [];
    private int _linesInFile;

    public EventStore(DataDirectory directory, ILogger<EventStore> log)
    {
        _path = directory.PathOf("events.jsonl");
        _log = log;
        try
        {
            if (!File.Exists(_path)) return;
            foreach (var line in File.ReadLines(_path))
            {
                _linesInFile++;
                try
                {
                    if (JsonSerializer.Deserialize(line, NutJson.Default.EventEntry) is { } e) _events.Add(e);
                }
                catch (JsonException)
                {
                    // A line cut off by a power failure.
                }
            }
            Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(e, "The event history cannot be read");
        }
    }

    public event Action<EventEntry>? Added;

    public IReadOnlyList<EventEntry> Recent
    {
        get { lock (_events) return [.. _events]; }
    }

    public void Add(EventKind kind, string? ups = null, ShutdownReason reason = ShutdownReason.None)
    {
        var entry = new EventEntry(DateTimeOffset.UtcNow, kind, ups, reason);
        var harmless = kind is EventKind.ServiceStarted or EventKind.ConfigurationChanged
            or EventKind.PowerRestored or EventKind.ConnectionRestored;
        _log.Log(harmless ? LogLevel.Information : LogLevel.Warning, "{Kind} {Ups} {Reason}", kind, ups, reason);
        lock (_events)
        {
            _events.Add(entry);
            Trim();
            try
            {
                if (_linesInFile >= Limit * 2)
                {
                    File.WriteAllLines(_path, _events.Select(Serialize));
                    _linesInFile = _events.Count;
                }
                else
                {
                    File.AppendAllText(_path, Serialize(entry) + "\n");
                    _linesInFile++;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning(e, "The event history cannot be written");
            }
        }
        Added?.Invoke(entry);
    }

    private static string Serialize(EventEntry e) => JsonSerializer.Serialize(e, NutJson.Default.EventEntry);

    private void Trim()
    {
        if (_events.Count > Limit) _events.RemoveRange(0, _events.Count - Limit);
    }
}
