using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NutClient.Core;

namespace NutClient.Tests;

/// <summary>Checks every language in Strings\ against en-US, so a new translation cannot miss a text.</summary>
public partial class TranslationTests
{
    private static string AppDirectory([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src", "NutClient.App"));

    private static Dictionary<string, string> Load(string language) =>
        XDocument.Load(Path.Combine(AppDirectory(), "Strings", language, "Resources.resw")).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);

    public static TheoryData<string> Languages() =>
        [.. Directory.GetDirectories(Path.Combine(AppDirectory(), "Strings")).Select(d => Path.GetFileName(d))];

    [Theory]
    [MemberData(nameof(Languages))]
    public void Every_language_is_complete(string language)
    {
        var reference = Load("en-US");
        var texts = Load(language);
        Assert.Equal(reference.Keys.Order(), texts.Keys.Order());
        foreach (var (key, text) in texts)
        {
            Assert.False(string.IsNullOrWhiteSpace(text), key);
            Assert.Equal(Placeholder().Matches(reference[key]).Select(m => m.Value).Order(),
                Placeholder().Matches(text).Select(m => m.Value).Order());
        }
    }

    [Fact]
    public void Every_text_used_exists()
    {
        var texts = Load("en-US");
        var files = Directory.EnumerateFiles(AppDirectory(), "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\")).ToList();
        foreach (var xaml in files.Where(f => f.EndsWith(".xaml")))
            foreach (Match m in Uid().Matches(File.ReadAllText(xaml)))
                Assert.Contains(texts.Keys, k => k.StartsWith(m.Groups[1].Value + "."));
        foreach (var code in files.Where(f => f.EndsWith(".cs")))
            foreach (Match m in Key().Matches(File.ReadAllText(code)))
                Assert.Contains(m.Groups[1].Value, texts.Keys);

        // Keys that are put together at run time.
        var composed = Enum.GetNames<ConnectionProblem>().Where(n => n != "None").Select(n => $"Problem_{n}")
            .Concat(Enum.GetNames<ShutdownReason>().Where(n => n != "None").Select(n => $"Reason_{n}"))
            .Concat(Enum.GetNames<EventKind>().Select(n => $"Event_{n}"))
            .Concat(Enum.GetNames<LoginState>().Select(n => $"Login_{n}"));
        foreach (var key in composed) Assert.Contains(key, texts.Keys);
    }

    [GeneratedRegex(@"\{\d[^}]*\}")]
    private static partial Regex Placeholder();
    [GeneratedRegex("x:Uid=\"(\\w+)\"")]
    private static partial Regex Uid();
    [GeneratedRegex("Texts\\.(?:Get|Format)\\(\"(\\w+)\"")]
    private static partial Regex Key();
}
