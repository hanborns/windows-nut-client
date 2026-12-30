using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using NutClient.Core;

namespace NutClient.App;

/// <summary>Command line: --tray (start without window), --lang LANGUAGE, --theme light|dark, --pipe NAME (development).</summary>
public static class Program
{
    private const string ShowEventName = @"Local\NutClient.App.Show";

    public static string PipeName { get; private set; } = Ipc.PipeName;

    [STAThread]
    public static int Main(string[] args)
    {
        string? Option(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        PipeName = Option("--pipe") ?? Ipc.PipeName;

        // The elevated helper: hands one configuration to the service and ends.
        if (Option(ConfigSaver.HelperArgument) is { } channel)
            return ConfigSaver.RunHelperAsync(channel, PipeName).GetAwaiter().GetResult();

        // One instance per session; a second start opens the window of the first.
        // A development instance with its own pipe runs next to an installed one.
        var eventName = PipeName == Ipc.PipeName ? ShowEventName : $"{ShowEventName}.{PipeName}";
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, eventName, out var isFirst);
        if (!isFirst)
        {
            if (!args.Contains("--tray")) show.Set();
            return 0;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        if (Option("--lang") is { } language)
            Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = language;

        Application.Start(_ =>
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(queue));
            var app = new App(startHidden: args.Contains("--tray"), theme: Option("--theme"));
            ThreadPool.RegisterWaitForSingleObject(show, (_, _) => queue.TryEnqueue(() => app.ShowMainWindow()), null, -1, false);
        });
        return 0;
    }
}
