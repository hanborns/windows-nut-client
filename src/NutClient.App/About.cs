using System.Diagnostics;
using System.Reflection;

namespace NutClient.App;

/// <summary>Origin and licence of the program.</summary>
public static class About
{
    public const string AuthorName = "Hanno Borns";
    public const string AuthorPage = "https://github.com/hanborns";
    public const string Repository = AuthorPage + "/windows-nut-client";
    public const string Issues = Repository + "/issues";
    public const string License = "LICENSE.txt";
    /// <summary>Put together by the release build, so it is missing in a development build.</summary>
    public const string Notices = "THIRD-PARTY-NOTICES.txt";

    public static string Copyright => typeof(About).Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? "";

    public static string PathOf(string file) => Path.Combine(AppContext.BaseDirectory, file);

    /// <summary>Opens a web page or an installed file with the user's default program.</summary>
    public static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target.StartsWith("https://") ? target : PathOf(target)) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No program is registered for it, or the user cancelled the choice.
        }
    }
}
