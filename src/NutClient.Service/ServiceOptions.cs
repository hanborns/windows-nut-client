global using Microsoft.Extensions.DependencyInjection;
global using Microsoft.Extensions.Hosting;
global using Microsoft.Extensions.Logging;

namespace NutClient.Service;

/// <summary>Overridable from the command line for development: --data DIR --pipe NAME --no-shutdown.</summary>
public sealed record ServiceOptions
{
    public string DataDirectory { get; init; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NutClient");
    public bool ProtectDataDirectory { get; init; } = true;
    public string PipeName { get; init; } = Core.Ipc.PipeName;
    public bool NeverShutDown { get; init; }

    public static ServiceOptions Parse(string[] args)
    {
        var options = new ServiceOptions();
        for (var i = 0; i < args.Length; i++)
        {
            options = args[i] switch
            {
                "--data" when i + 1 < args.Length => options with { DataDirectory = Path.GetFullPath(args[++i]), ProtectDataDirectory = false },
                "--pipe" when i + 1 < args.Length => options with { PipeName = args[++i] },
                "--no-shutdown" => options with { NeverShutDown = true },
                _ => options,
            };
        }
        return options;
    }
}
