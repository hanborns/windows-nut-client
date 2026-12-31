using System.Diagnostics;
using System.IO.Pipelines;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using NutClient.Core;

namespace NutClient.App;

/// <summary>What the service last reported. Changes and events are raised on the UI thread.</summary>
public sealed class AppState(DispatcherQueue queue, string pipeName)
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);

    private long _receivedAt;
    private long? _outageLostAt;

    public bool ServiceAvailable { get; private set; }

    /// <summary>False until the first attempt to reach the service has ended.</summary>
    public bool Contacted { get; private set; }
    public ServiceSnapshot Snapshot { get; private set; } = new();
    public ClientConfig Config { get; private set; } = new();

    /// <summary>Oldest first.</summary>
    public List<EventEntry> Events { get; } = [];

    public event Action? Changed;
    public event Action? EventsChanged;
    public event Action<EventEntry>? EventReceived;

    public bool Configured => Config.Ups.Count > 0;

    public bool OutageActive => ServiceAvailable && Configured
        && (Snapshot.Plan.Initiated || Snapshot.Ups.Any(u => u.OnBattery || u.ForcedShutdown));

    /// <summary>1 on battery, 2 battery low, 3 FSD.</summary>
    public int OutageLevel => PrimaryUps is not { } ups ? 0 : ups.ForcedShutdown ? 3 : ups.LowBattery ? 2 : ups.OnBattery ? 1 : 0;

    /// <summary>The UPS was last seen on battery, but that was long ago.</summary>
    public bool OutageStale => _outageLostAt is { } at && Stopwatch.GetElapsedTime(at) >= StaleAfter;

    /// <summary>The UPS that matters most when there is room for only one.</summary>
    public UpsSnapshot? PrimaryUps => Snapshot.Ups
        .OrderByDescending(u => u.ForcedShutdown).ThenByDescending(u => u.LowBattery).ThenByDescending(u => u.OnBattery)
        .FirstOrDefault();

    private double Age => Stopwatch.GetElapsedTime(_receivedAt).TotalSeconds;

    /// <summary>Counts down between two reports of the service.</summary>
    public double? SecondsUntilShutdown => Snapshot.Plan.SecondsLeft is { } s ? Math.Max(0, s - Age) : null;

    public void Start() => _ = Task.Run(RunAsync);

    private async Task RunAsync()
    {
        while (true)
        {
            try
            {
                await using var pipe = Connect(pipeName);
                await pipe.ConnectAsync(3000);
                var reader = PipeReader.Create(pipe);
                while (await Ipc.ReadAsync(reader, CancellationToken.None) is { } message)
                    queue.TryEnqueue(() => Apply(message));
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                // Not running or restarting.
            }
            queue.TryEnqueue(() =>
            {
                var changed = ServiceAvailable || !Contacted;
                ServiceAvailable = false;
                Contacted = true;
                if (changed) Changed?.Invoke();
            });
            await Task.Delay(1500);
        }
    }

    /// <summary>Opens the pipe with just the rights the service grants and without lending it our identity.</summary>
    public static NamedPipeClientStream Connect(string name) => new(".", name, PipeAccessRights.ReadWrite,
        System.IO.Pipes.PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);

    private void Apply(IpcMessage message)
    {
        if (message.Snapshot is { } snapshot)
        {
            Snapshot = snapshot;
            _receivedAt = Stopwatch.GetTimestamp();
            ServiceAvailable = Contacted = true;
            var affected = snapshot.Ups.Where(u => u.OnBattery || u.ForcedShutdown).ToList();
            if (affected.Count > 0 && affected.All(u => u.Connection == ConnectionState.Lost)) _outageLostAt ??= _receivedAt;
            else _outageLostAt = null;
            Changed?.Invoke();
        }
        if (message.Config is { } config)
        {
            Config = config;
            Changed?.Invoke();
        }
        if (message.History is { } history)
        {
            Events.Clear();
            Events.AddRange(history);
            EventsChanged?.Invoke();
        }
        if (message.Event is { } entry)
        {
            Events.Add(entry);
            if (Events.Count > 500) Events.RemoveAt(0);
            EventsChanged?.Invoke();
            EventReceived?.Invoke(entry);
        }
    }
}
