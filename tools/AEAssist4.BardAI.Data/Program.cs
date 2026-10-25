namespace AEAssist4.BardAI.Data;

/// <summary>
/// `AEAssist4.BardAI.Data` 的命令入口（B0.5 工程脚手架）：数据管道负责把 FFLogs v2 事件归一、
/// 推导 facts 草案、生成共识轴与参考集清单。**不引用世界**——facts 与轴不能用我们自己的模拟器当证据，
/// 否则是循环论证（见 `docs/ai-acr/target-architecture.md` 的「两条边界」）。
///
/// 这一轮只有骨架：`data --help` 列出四个子命令，四个子命令都只报「B2/B5 落地」并以退出码 2 结束。
/// 不做静默 0：一个还没实现的管道打 0 会让 CI 与脚本以为数据已经产出。
/// </summary>
public static class Program
{
    /// <summary>四个计划中的子命令。</summary>
    private static readonly string[] Subcommands = ["ingest", "facts", "axes", "reference"];

    /// <summary>入口：`data --help` / `data &lt;subcommand&gt;`。</summary>
    public static int Main(string[] args)
    {
        if (args.Length == 0 || IsHelp(args[0]))
        {
            PrintHelp();
            return 0;
        }

        if (!string.Equals(args[0], "data", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"unknown command '{args[0]}' (expected 'data').");
            return 2;
        }

        if (args.Length == 1 || IsHelp(args[1]))
        {
            PrintHelp();
            return 0;
        }

        var subcommand = args[1];
        for (var index = 0; index < Subcommands.Length; index++)
        {
            if (!string.Equals(Subcommands[index], subcommand, StringComparison.Ordinal))
                continue;
            Console.Error.WriteLine(
                $"data {subcommand}: lands with B2/B5 (not implemented in the B0.5 scaffold).");
            return 2;
        }

        Console.Error.WriteLine(
            $"unknown data subcommand '{subcommand}' (expected ingest|facts|axes|reference).");
        return 2;
    }

    private static bool IsHelp(string argument) =>
        string.Equals(argument, "--help", StringComparison.Ordinal)
        || string.Equals(argument, "-h", StringComparison.Ordinal)
        || string.Equals(argument, "help", StringComparison.Ordinal);

    private static void PrintHelp()
    {
        Console.WriteLine("""
            AEAssist4.BardAI.Data

              data ingest     [--corpus=<dir>] [--report=<path>]
                              Pull / normalize FFLogs v2 events into artifacts/fflogs/**.
              data facts      [--corpus=<dir>] [--report=<path>] [--fight=<id>]
                              Derive a facts draft (actions / statuses / gauge) from cached events.
              data axes       [--corpus=<dir>] [--report=<dir>] [--min-parses=<n>]
                              Build consensus boss axes from a reference set.
              data reference  [--corpus=<dir>] [--report=<dir>] [--min-parses=<n>]
                              Build the reference sequence list used by kpi-reference / thresholds.

            This is the B0.5 scaffold: every subcommand currently reports "lands with B2/B5"
            and exits 2. It never exits 0 without producing its declared output.

            Boundary: this assembly references the BCL only. It must not reference
            AEAssist4 / AEAssist4.Simulation / AEAssist.ACR.BardAI (cycle argument), enforced by
            test/AEAssist4.BardAI.Fidelity.
            """);
    }
}
