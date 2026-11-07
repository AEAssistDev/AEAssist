using AEAssist4.CombatRoutine.DataPipeline.Alignment;
using AEAssist4.CombatRoutine.DataPipeline.Axes;
using AEAssist4.CombatRoutine.DataPipeline.Buffs;
using AEAssist4.CombatRoutine.DataPipeline.Facts;
using AEAssist4.CombatRoutine.DataPipeline.Reference;
using AEAssist4.CombatRoutine.DataPipeline.Scoring;
using AEAssist4.CombatRoutine.DataPipeline.Top20;

namespace AEAssist4.CombatRoutine.DataPipeline;

/// <summary>
/// `AEAssist4.CombatRoutine.DataPipeline` 的命令入口：数据管道负责把 FFLogs v2 事件归一、
/// 推导 facts 草案、生成共识轴与参考集清单。不引用世界——facts 与轴不能拿本仓库的模拟器当证据，
/// 否则是循环论证（见 `docs/ai-acr/target-architecture.md` 的「两条边界」）。
///
/// `data facts` 复核 DoT 全局时钟；`data axes` 出逐秒共识轴并与人工轴对比；
/// `data buffs` 出队友 buff / 自己 buff 的相位分布；`data ingest` 把"已有 v2 缓存"归一成参考序列；
/// `data reference` 出参考集的冻结清单。不做静默 0：未实现的管道打 0 会让 CI 与脚本以为数据已经产出。
/// </summary>
public static class Program
{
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
        if (string.Equals(subcommand, "facts", StringComparison.Ordinal))
            return FactsDotClockCommand.Run(args[2..]);

        if (string.Equals(subcommand, "axes", StringComparison.Ordinal))
            return BardAxesCommand.Run(args[2..]);

        if (string.Equals(subcommand, "buffs", StringComparison.Ordinal))
            return PartyBuffsCommand.Run(args[2..]);

        if (string.Equals(subcommand, "audit", StringComparison.Ordinal))
            return Top20AuditCommand.Run(args[2..]);

        if (string.Equals(subcommand, "score", StringComparison.Ordinal))
            return Top20ScoreCommand.Run(args[2..]);

        if (string.Equals(subcommand, "ingest", StringComparison.Ordinal))
            return IngestCommand.Run(args[2..]);

        if (string.Equals(subcommand, "reference", StringComparison.Ordinal))
            return ReferenceManifestCommand.Run(args[2..]);

        if (string.Equals(subcommand, "align", StringComparison.Ordinal))
            return FactAlignmentCommand.Run(args[2..]);

        Console.Error.WriteLine(
            $"unknown data subcommand '{subcommand}' (expected ingest|facts|axes|buffs|audit|score|reference|align).");
        return 2;
    }

    private static bool IsHelp(string argument) =>
        string.Equals(argument, "--help", StringComparison.Ordinal)
        || string.Equals(argument, "-h", StringComparison.Ordinal)
        || string.Equals(argument, "help", StringComparison.Ordinal);

    private static void PrintHelp()
    {
        Console.WriteLine("""
            AEAssist4.CombatRoutine.DataPipeline

              data ingest     [--corpus=artifacts/fflogs] [--set=reference]
                              [--report=<code>] [--fight=<id>] [--actor=<id>]
                              [--facts=artifacts/codegen/facts.json] [--out=<path>]
                              Normalize already-cached v2 events into <corpus>/<set>/reference-sequences.jsonl.
                              Zero network, zero credentials: the downloader is fflogs-v2-fetch.
              data facts      [--corpus=<dir>] [--report=<path>] [--fight=<id>]
                              Recheck the DoT global tick clock from cached v2 events.
              data axes       [--set=reference|reference-101|reference-102] [--fight=<id>]
                              [--out=artifacts/reports/axes] --generated-on=YYYY-MM-DD
                              [--confidence=0.8] [--corpus=artifacts/fflogs]
                              [--schedules=test/AEAssist4.Simulation/Schedules]
                              Build the per-second machine consensus axis and gate it against the human axis.
              data buffs      [--set=reference|reference-101|reference-102] [--fight=<id>]
                              [--out=artifacts/reports/party-buffs] --generated-on=YYYY-MM-DD
                              [--corpus=artifacts/fflogs]
                              Build the per-fight teammate-buff / own-buff phase distributions from v2 events.
              data audit      [--corpus=artifacts/fflogs] [--out=artifacts/reports/data/top20-audit.json]
                              --generated-on=YYYY-MM-DD --source-commit=<sha>
                              [--source-worktree=clean|dirty|unknown]
                              [--schedules=test/AEAssist4.Simulation/Schedules]
                              [--set=reference|reference-101|reference-102]
                              Freeze the reference sets into one versioned manifest: identity, knownness,
                              SHA256 of every consumed file, exclusions, report/player clusters, per-report split.
              data score      --results=<path> --generated-on=YYYY-MM-DD
                              [--manifest=artifacts/reports/data/top20-audit.json]
                              [--out=artifacts/reports/data/top20-score.json]
                              [--model-error=<path>] [--kpis=<path>] [--party-weight=0]
                              [--repetitions=10000] [--seed=N] [--gate=0.98] [--exceed=1.00]
                              [--primary-fight=<name>]
                              Score the paired AI/human rows: equal-weight ratio of means, report-clustered
                              bootstrap with a one-sided 5% bound, Holm or pre-registered superiority, and
                              KPI direction bounds. Damage certification needs a --model-error certificate.
              data align      [--corpus=artifacts/fflogs] [--sets=reference,reference-101,reference-102]
                              [--report=artifacts/reports/facts-alignment/facts-readings.json]
                              [--grace-ms=1900] --generated-on=YYYY-MM-DD
                              Read GCD interval, multiplier, DoT grace and 3 s tick phase from cached v2 parses.
                              Writes brd-facts-alignment-v1; zero network, zero credentials.
              data reference  [--corpus=artifacts/fflogs] [--set=reference] [--min-parses=1]
                              [--facts=artifacts/codegen/facts.json]
                              [--sequences=<path>] [--out=<path>]
                              Freeze the reference set into <corpus>/<set>/manifest.json: parse count,
                              kind split, per-guid histogram, per-parse identity, action-table hash.

            `data facts` reads v2 caches and writes the dot-clock report; it never writes the cache.
            `data axes` reads the reference set's 20 v2 caches and writes one `<fight>.json` per fight plus
            `summary.json`; it never overwrites the human schedule files.
            `data buffs` reads the same 20 caches and writes the teammate-buff / own-buff phase report
            (`brd-party-buffs-v1`); it never writes the schedule or the cache.
            `data audit` is cache-only: zero network, zero credential access, zero corpus writes. It fails
            closed (exit 1) when a required gate is not PASS, e.g. a missing `--source-commit`.
            `data score` reads only the frozen manifest plus the two-sided row file (and the optional
            certificate / KPI declarations): zero network, zero credentials, no model weights, no damage recompute.
            `data ingest` and `data reference` are cache-only too: zero network, zero credentials. `ingest`
            rewrites the sequence file from caches that are already on disk, `reference` freezes it into a
            manifest. None of them exit 0 without producing their declared output.

            Boundary: this assembly references the BCL only. It must not reference
            AEAssist4 / AEAssist4.Simulation / AEAssist.ACR.BardAI (cycle argument), enforced by
            test/AEAssist4.CombatRoutine.Fidelity.
            """);
    }
}
