using System.Diagnostics;
using System.Globalization;

using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze gene-miner`：从悔值 ledger 挖模式、把模式翻成今天策略能吃的基因候选、逐候选跑配对验证
/// （只读研究命令，不进生产策略）。
///
/// <para>
/// 用法：<c>analyze gene-miner --allow-research [--min-support=5] [--min-mean-regret=0] [--top=20]
/// [--max-candidates=8] [--perturb=N] [--set=reference-101] [--rank=1] [--landscape=auto]
/// [--step-ms=0] [--out=artifacts/analysis/gene-miner.md]</c>。
/// </para>
/// <para>
/// 退出码：参数错误 / 缺 facts / 数据缺失 / 回放失败 → 2；读数写完 → 0；
/// 读数写完但 ledger 出现负 regret（两把尺子不是同一把）→ 3。
/// </para>
/// </summary>
internal static class GeneMinerCommand
{
    /// <summary>入口（args[0] = `analyze`，args[1] = `gene-miner`）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        GeneMinerOptions options;
        try
        {
            options = GeneMinerOptions.Parse(args);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        if (!options.AllowResearch)
        {
            Console.Error.WriteLine(
                "analyze gene-miner replays a fight for the regret ledger and runs paired episodes per candidate; "
                + "it is research-only; pass --allow-research.");
            return 2;
        }

        try
        {
            TrainingWorld.Configure(options.AllowResearch);
            FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        }
        catch (Exception exception) when (exception is ProfileNotCalibratedException or IOException
                                              or ArgumentException or DirectoryNotFoundException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        var elapsed = Stopwatch.StartNew();
        GeneMinerReport report;
        try
        {
            report = new GeneMinerExperiment(options, Console.WriteLine).Run();
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or InvalidDataException
                                              or InvalidOperationException
                                              or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        elapsed.Stop();
        try
        {
            var path = RepositoryPath.Resolve(options.OutputPath, GeneMinerOptions.DefaultOutputPath);
            GeneMinerMarkdown.Write(report, path);
            Print(report, path, elapsed.Elapsed);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        // 与 `analyze priority-model` 同一条门：负 regret 说明贪心与重解不是同一把尺子，读数作废。
        if (report.LedgerNegatives > 0)
        {
            Console.Error.WriteLine(
                "NEGATIVE-REGRET: at least one decision point scored below its greedy choice; see the priority-model ledger.");
            return 3;
        }

        return 0;
    }

    // 控制台摘要：英文，便于 CI 日志与终端检索；耗时只在这里，不进 markdown。
    private static void Print(GeneMinerReport report, string path, TimeSpan elapsed)
    {
        var invariant = CultureInfo.InvariantCulture;
        Console.WriteLine(string.Create(
            invariant,
            $"patterns raw={report.RawPatternCount} gated={report.GatedPatternCount} "
            + $"passing={report.PassingPatternCount} shown={Math.Min(report.TopPatterns, report.RawPatternCount)}"));
        Console.WriteLine(string.Create(
            invariant,
            $"funnel candidates={report.PassingPatternCount} needsMechanism={report.NotExecutablePatternCount} "
            + $"support={report.SupportRejectedPatternCount} underCovered={report.UnderCovered.Count} "
            + $"mean={report.MeanRejectedPatternCount} unscored={report.UnscoredPatternCount} "
            + $"noDifference={report.NoDifferencePatternCount}"));
        Console.WriteLine(string.Create(
            invariant,
            $"candidates={report.Candidates.Count} accepted={report.AcceptedCount} rejected={report.RejectedCount} "
            + $"inert={report.InertCount} dropped={report.DroppedCandidates}"));
        Console.WriteLine(string.Create(
            invariant,
            $"diagnostics={report.Diagnostics.Count} injected={report.DiagnosticInjectedCount} "
            + $"rejected={report.DiagnosticRejectedCount}"));
        Console.WriteLine(string.Create(
            invariant,
            $"control scenes={report.Control.Scenes} differences={report.Control.Differences} "
            + $"applied={report.Control.Applied} equivalent={report.Control.Equivalent}"));
        Console.WriteLine(string.Create(
            invariant,
            $"scenes={report.Scenes.Count} thresholds minSupport={report.MinSupport} "
            + $"minMeanRegret={report.MinMeanRegret.ToString("0.###", invariant)} "
            + $"horizons={string.Join(",", report.Horizons)}"));
        foreach (var item in report.Candidates)
            PrintCandidate(item);
        foreach (var item in report.Diagnostics)
            PrintCandidate(item);

        Console.WriteLine(string.Create(
            invariant,
            $"elapsedMs={elapsed.TotalMilliseconds:0} markdown={RepositoryPath.Display(path)}"));
    }

    private static void PrintCandidate(GeneCandidateReport item)
    {
        var invariant = CultureInfo.InvariantCulture;
        Console.WriteLine(string.Create(
            invariant,
            $"candidate {item.Id} {item.Candidate.KindName} {item.Candidate.Parameter} "
            + $"verdict={(item.Pair.Inert ? "inert" : item.Pair.Accepted ? "accept" : "reject")} "
            + $"applied={item.Pair.Applied} "
            + $"aggregate={item.Pair.AggregatePercent.ToString("+0.000%;-0.000%;0.000%", invariant)} "
            + $"worst={item.Pair.WorstDelta.ToString("0.###", invariant)}"));
    }
}
