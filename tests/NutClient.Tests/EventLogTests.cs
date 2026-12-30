using System.Diagnostics;
using NutClient.Core;
using NutClient.Service;

namespace NutClient.Tests;

public class EventLogTests
{
    [Fact]
    public void Every_event_has_its_own_id_and_text()
    {
        var all = Enum.GetValues<EventKind>().Select(k => WindowsEventLog.Describe(new(DateTimeOffset.UtcNow, k))).ToList();
        Assert.Equal(all.Count, all.Select(e => e.Id).Distinct().Count());
        Assert.DoesNotContain(all, e => e.Id == 999);
    }

    [Fact]
    public void Ups_and_reason_are_named()
    {
        var (id, type, text) = WindowsEventLog.Describe(new(DateTimeOffset.UtcNow, EventKind.ShutdownFailed, "rack", ShutdownReason.LowBattery));
        Assert.Equal((402, EventLogEntryType.Error), (id, type));
        Assert.Equal("Windows could not be shut down.\r\nUPS: rack\r\nReason: The UPS battery is low.", text);
        foreach (var reason in Enum.GetValues<ShutdownReason>().Where(r => r != ShutdownReason.None))
            Assert.DoesNotContain(reason.ToString(), WindowsEventLog.Describe(new(DateTimeOffset.UtcNow, EventKind.ShutdownStarted, null, reason)).Text);
    }

    /// <summary>The README documents the IDs, and monitoring rules of users depend on them.</summary>
    [Fact]
    public void The_readme_lists_every_id()
    {
        var readme = File.ReadAllText(Path.Combine(Repository(), "README.md"));
        foreach (var kind in Enum.GetValues<EventKind>())
            Assert.Contains($"| {WindowsEventLog.Describe(new(DateTimeOffset.UtcNow, kind)).Id} |", readme);
    }

    private static string Repository([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
}
