using System.Diagnostics;

namespace NutClient.Service;

public interface IShutdownAction
{
    /// <summary>Returns false when Windows refused.</summary>
    bool ShutDown();
}

public sealed class WindowsShutdown(ServiceOptions options, ILogger<WindowsShutdown> log) : IShutdownAction
{
    public bool ShutDown()
    {
        if (options.NeverShutDown)
        {
            log.LogWarning("Shutdown suppressed by --no-shutdown");
            return true;
        }
        try
        {
            // /f: a program with unsaved data must not hold up the shutdown until the battery is empty.
            // Reason 6:12 is "power failure: environment".
            using var process = Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/s /f /t 0 /d u:6:12")
            { UseShellExecute = false, CreateNoWindow = true })!;
            if (!process.WaitForExit(10_000) || process.ExitCode == 0) return true;
            log.LogError("shutdown.exe failed with exit code {Code}", process.ExitCode);
        }
        catch (Exception e)
        {
            log.LogError(e, "shutdown.exe could not be started");
        }
        return false;
    }
}
