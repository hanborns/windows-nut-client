using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipelines;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using NutClient.Core;
using PipeOptions = System.IO.Pipes.PipeOptions;

namespace NutClient.App;

public enum SaveOutcome { Saved, Cancelled, AccessDenied, Invalid, Failed }

/// <summary>
/// Saves the configuration. The app itself runs without administrator rights, so it starts itself once with elevation
/// (UAC prompt) and gives that process the configuration through a private pipe; nothing touches the disk.
/// </summary>
public static partial class ConfigSaver
{
    public const string HelperArgument = "--apply-config";

    public static async Task<SaveOutcome> SaveAsync(ClientConfig config)
    {
        var channel = $"NutClient.Save.{Guid.NewGuid():N}";
        var security = new PipeSecurity();
        using (var me = WindowsIdentity.GetCurrent())
            security.AddAccessRule(new PipeAccessRule(me.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        // The elevated process may belong to a different administrator account.
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));

        await using var pipe = NamedPipeServerStreamAcl.Create(channel, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, security);
        try
        {
            using var helper = await Task.Run(() => Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                Verb = "runas",
                UseShellExecute = true,
                ArgumentList = { HelperArgument, channel, "--pipe", Program.PipeName },
            }));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await pipe.WaitForConnectionAsync(timeout.Token);
            await Ipc.WriteAsync(pipe, new IpcMessage { Save = config }, timeout.Token);
            var answer = await Ipc.ReadAsync(PipeReader.Create(pipe), timeout.Token);
            return answer?.Saved switch
            {
                SaveResult.Ok => SaveOutcome.Saved,
                SaveResult.AccessDenied => SaveOutcome.AccessDenied,
                SaveResult.Invalid => SaveOutcome.Invalid,
                _ => SaveOutcome.Failed,
            };
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) // ERROR_CANCELLED: UAC prompt declined
        {
            return SaveOutcome.Cancelled;
        }
        catch (Exception e) when (e is Win32Exception or IOException or OperationCanceledException)
        {
            return SaveOutcome.Failed;
        }
    }

    /// <summary>Runs in the elevated process.</summary>
    public static async Task<int> RunHelperAsync(string channel, string servicePipe)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var ct = timeout.Token;
            await using var app = AppState.Connect(channel);
            await app.ConnectAsync(ct);
            var request = await Ipc.ReadAsync(PipeReader.Create(app), ct);
            var result = SaveResult.Failed;
            try
            {
                await using var service = AppState.Connect(servicePipe);
                await service.ConnectAsync(5000, ct);
                if (request?.Save is not null && IsRealService(service))
                {
                    await Ipc.WriteAsync(service, new IpcMessage { Save = request.Save }, ct);
                    var reader = PipeReader.Create(service);
                    while (await Ipc.ReadAsync(reader, ct) is { } answer)
                    {
                        if (answer.Saved is not { } saved) continue;
                        result = saved;
                        break;
                    }
                }
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
            {
            }
            await Ipc.WriteAsync(app, new IpcMessage { Saved = result }, ct);
            app.WaitForPipeDrain();
            return result == SaveResult.Ok ? 0 : 1;
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
            return 1;
        }
    }

    /// <summary>
    /// The configuration contains a password. Make sure the pipe belongs to the installed service and not to a program
    /// that took the name while the service was stopped.
    /// </summary>
    private static bool IsRealService(NamedPipeClientStream pipe)
    {
#if DEBUG
        if (Program.PipeName != Ipc.PipeName) return true;
#endif
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverPid)) return false;
        var manager = OpenSCManager(null, null, 0x0001 /* SC_MANAGER_CONNECT */);
        if (manager == 0) return false;
        var service = OpenService(manager, Ipc.ServiceName, 0x0004 /* SERVICE_QUERY_STATUS */);
        try
        {
            return service != 0
                && QueryServiceStatusEx(service, 0, out var status, Marshal.SizeOf<ServiceStatusProcess>(), out _)
                && status.ProcessId != 0 && status.ProcessId == serverPid;
        }
        finally
        {
            if (service != 0) CloseServiceHandle(service);
            CloseServiceHandle(manager);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public uint ServiceType, CurrentState, ControlsAccepted, ExitCode, SpecificExitCode, CheckPoint, WaitHint, ProcessId, Flags;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "OpenSCManagerW")]
    private static extern nint OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "OpenServiceW")]
    private static extern nint OpenService(nint manager, string name, uint access);

    [DllImport("advapi32.dll")]
    private static extern bool QueryServiceStatusEx(nint service, int level, out ServiceStatusProcess status, int size, out int needed);

    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(nint handle);
}
