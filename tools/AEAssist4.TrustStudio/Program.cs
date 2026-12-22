using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace AEAssist4.TrustStudio;

/// <summary>
/// Trust Studio 独立桌面命令行入口：启动本地回环 HTTP 服务并自动打开默认浏览器。
/// </summary>
[SuppressMessage(
    "AEAssist4",
    "AEAS0010",
    Justification = "Standalone CLI entry point runs async loopback HTTP studio server until Ctrl+C.")]
public static class Program
{
    /// <summary>命令行主入口。</summary>
    public static async Task<int> Main(string[] args)
    {
        var port = TrustStudioOptions.DefaultCliPort;
        string? scriptsDir = null;
        string? overridesDir = null;
        string? logsDir = null;
        string? cacheDir = null;
        var lang = "auto";
        var openBrowser = true;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--port" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out port) || port is < 0 or > 65535)
                    {
                        Console.Error.WriteLine("[TrustStudio] Invalid --port value.");
                        return 2;
                    }
                    break;
                case "--scripts-dir" when i + 1 < args.Length:
                    scriptsDir = args[++i];
                    break;
                case "--overrides-dir" when i + 1 < args.Length:
                    overridesDir = args[++i];
                    break;
                case "--logs-dir" when i + 1 < args.Length:
                    logsDir = args[++i];
                    break;
                case "--cache-dir" when i + 1 < args.Length:
                    cacheDir = args[++i];
                    break;
                case "--lang" when i + 1 < args.Length:
                    lang = args[++i];
                    break;
                case "--no-browser":
                    openBrowser = false;
                    break;
                case "--help":
                case "-h":
                    PrintUsage();
                    return 0;
            }
        }

        var options = new TrustStudioOptions
        {
            Port = port,
            ScriptsDirectory = scriptsDir,
            OverridesDirectory = overridesDir,
            CombatLogsDirectory = logsDir,
            CacheDirectory = cacheDir,
            Lang = lang,
            OpenBrowser = openBrowser,
        };

        await using var server = new TrustStudioServer(options);
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        Console.WriteLine($"[TrustStudio] Listening on {server.BaseUri}");
        Console.WriteLine($"[TrustStudio] Scripts : {server.Workspace.ScriptsDirectory}");
        Console.WriteLine($"[TrustStudio] Overrides: {server.Workspace.OverridesDirectory}");
        Console.WriteLine($"[TrustStudio] Indexed : {server.Workspace.Index.Duties.Length} duties loaded.");
        Console.WriteLine("[TrustStudio] Press Ctrl+C to stop.");

        if (openBrowser)
        {
            try
            {
                Process.Start(new ProcessStartInfo(server.BaseUri.ToString()) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[TrustStudio] Failed to launch browser automatically: {ex.Message}");
            }
        }

        await server.RunAsync(cts.Token).ConfigureAwait(false);
        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("AEAssist4 Trust Studio (Loopback Visual Flow / Boss Strategy / 2D Replay Tool)");
        Console.WriteLine("Usage: dotnet AEAssist4.TrustStudio.dll [options]");
        Console.WriteLine("  --port <0..65535>       Loopback port (default: 39480, 0 = auto)");
        Console.WriteLine("  --scripts-dir <path>    Directory containing trust-index.json");
        Console.WriteLine("  --overrides-dir <path>  Directory for Config/Trust/Overrides/<DutyKey>/*.cs");
        Console.WriteLine("  --logs-dir <path>       Allowed directory for local combat-log-v1 .jsonl files");
        Console.WriteLine("  --cache-dir <path>      Roslyn compile cache directory");
        Console.WriteLine("  --lang <zh-CN|en|auto>  Initial UI language");
        Console.WriteLine("  --no-browser            Do not auto-open browser");
    }
}
