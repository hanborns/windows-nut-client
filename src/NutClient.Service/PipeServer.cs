using System.IO.Pipelines;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Threading.Channels;
using NutClient.Core;
using PipeOptions = System.IO.Pipes.PipeOptions;

namespace NutClient.Service;

/// <summary>Local interface for the tray app. Everybody signed in may read, only elevated administrators may save.</summary>
public sealed class PipeServer(ServiceOptions options, Supervisor supervisor, ConfigStore store, EventStore events, ILogger<PipeServer> log)
    : BackgroundService
{
    private const int MaxClients = 64;
    private const int MaxRequestBytes = 64 * 1024;
    private readonly SemaphoreSlim _slots = new(MaxClients);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var first = true;
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                await _slots.WaitAsync(ct);
                try
                {
                    pipe = Create(first);
                    first = false;
                    await pipe.WaitForConnectionAsync(ct);
                }
                catch
                {
                    _slots.Release();
                    throw;
                }
                _ = ServeAsync(pipe, ct);
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
                return;
            }
            catch (Exception e)
            {
                pipe?.Dispose();
                log.LogError(e, "The pipe is not available, trying again");
                try { await Task.Delay(2000, ct); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private NamedPipeServerStream Create(bool first)
    {
        var security = new PipeSecurity();
        void Rule(WellKnownSidType sid, PipeAccessRights rights, AccessControlType type = AccessControlType.Allow) =>
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(sid, null), rights, type));
        Rule(WellKnownSidType.NetworkSid, PipeAccessRights.FullControl, AccessControlType.Deny);
        Rule(WellKnownSidType.LocalSystemSid, PipeAccessRights.FullControl);
        Rule(WellKnownSidType.InteractiveSid, PipeAccessRights.ReadWrite);
        using var me = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(me.User!, PipeAccessRights.FullControl, AccessControlType.Allow));

        // The first instance must be ours, otherwise another program is posing as the service.
        var flags = PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None);
        return NamedPipeServerStreamAcl.Create(options.PipeName, PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, flags, 0, 0, security);
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stopping)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        var ct = cts.Token;
        var outbox = Channel.CreateBounded<IpcMessage>(256);

        // A client that does not read is dropped instead of piling up messages.
        void Send(IpcMessage message)
        {
            if (outbox.Writer.TryWrite(message)) return;
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        void OnSnapshot(ServiceSnapshot s) => Send(new IpcMessage { Snapshot = s });
        void OnConfig(ClientConfig c) => Send(new IpcMessage { Config = c });
        void OnEvent(EventEntry e) => Send(new IpcMessage { Event = e });

        try
        {
            await using (pipe)
            {
                Send(new IpcMessage { Config = ConfigStore.WithoutPasswords(store.Current) });
                Send(new IpcMessage { History = events.Recent });
                Send(new IpcMessage { Snapshot = supervisor.Snapshot() });
                supervisor.SnapshotPublished += OnSnapshot;
                supervisor.ConfigChanged += OnConfig;
                events.Added += OnEvent;

                var writing = Task.Run(async () =>
                {
                    await foreach (var m in outbox.Reader.ReadAllAsync(ct)) await Ipc.WriteAsync(pipe, m, ct);
                }, ct);
                var reading = Task.Run(async () =>
                {
                    var reader = PipeReader.Create(pipe);
                    while (await Ipc.ReadAsync(reader, ct, MaxRequestBytes) is { } request)
                        if (request.Save is { } config) Send(new IpcMessage { Saved = Save(pipe, config) });
                }, ct);
                await await Task.WhenAny(writing, reading);
                cts.Cancel();
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or JsonException or InvalidDataException or ObjectDisposedException)
        {
            // The app went away.
        }
        catch (Exception e)
        {
            log.LogWarning(e, "Error while talking to the app");
        }
        finally
        {
            supervisor.SnapshotPublished -= OnSnapshot;
            supervisor.ConfigChanged -= OnConfig;
            events.Added -= OnEvent;
            _slots.Release();
        }
    }

    private SaveResult Save(NamedPipeServerStream pipe, ClientConfig config)
    {
        try
        {
            if (!IsElevatedAdministrator(pipe)) return SaveResult.AccessDenied;
            if (config.Validate() is { } error)
            {
                log.LogWarning("Rejected configuration: {Error}", error);
                return SaveResult.Invalid;
            }
            supervisor.SaveConfig(config);
            return SaveResult.Ok;
        }
        catch (Exception e)
        {
            log.LogError(e, "The configuration could not be saved");
            return SaveResult.Failed;
        }
    }

    /// <summary>With UAC, the token of a program that was not elevated does not count as administrator.</summary>
    private static bool IsElevatedAdministrator(NamedPipeServerStream pipe)
    {
        WindowsIdentity? client = null;
        pipe.RunAsClient(() => client = WindowsIdentity.GetCurrent(ifImpersonating: true));
        using (client)
            return client is not null && new WindowsPrincipal(client).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
