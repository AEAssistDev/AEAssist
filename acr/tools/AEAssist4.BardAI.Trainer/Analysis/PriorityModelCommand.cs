using System.Globalization;
using AEAssist4.JobPack.Bard;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze priority-model`：单副本前瞻模型 + beam 求解 + 回放验证（只读研究命令，不进生产策略）。
///
/// <para>
/// 用法：<c>analyze priority-model --allow-research [--set=reference-101] [--rank=1] [--landscape=auto]
/// [--beam=32] [--epoch-ms=0] [--step-ms=0] [--horizon=8] [--rollout-beam=16]
/// [--rollout-lanes=Gcd|Gcd+Ogcd] [--out=artifacts/analysis/priority-model.md]</c>。
/// </para>
/// <para>
/// 退出码：参数错误 / 缺 facts / 数据缺失 / 基线或计划回放失败 → 2；读数写完 → 0；
/// 读数写完但后悔值 ledger 出现负 regret（两把尺子不是同一把）→ 3。
/// </para>
/// </summary>
internal static class PriorityModelCommand
{
    /// <summary>入口（args[0] = `analyze`，args[1] = `priority-model`）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        PriorityModelOptions options;
        try
        {
            options = PriorityModelOptions.Parse(args);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        if (!options.AllowResearch)
        {
            Console.Error.WriteLine(
                "analyze priority-model replays the same fight twice in the simulated world; "
                + "it is research-only; pass --allow-research.");
            return 2;
        }

        try
        {
            TrainingWorld.Configure(options.AllowResearch);
        }
        catch (Exception exception) when (exception is ProfileNotCalibratedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        PriorityModelReport report;
        try
        {
            report = new PriorityModelExperiment(options, Console.WriteLine).Run();
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or InvalidDataException
                                              or InvalidOperationException
                                              or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        try
        {
            var path = RepositoryPath.Resolve(options.OutputPath, PriorityModelOptions.DefaultOutputPath);
            PriorityModelMarkdown.Write(report, path);
            Print(report, path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        // 后悔值门：负 regret 说明贪心与重解不是同一把尺子（或重解不肯选自己算出的最优），读数作废。
        if (!report.Rollout.Ledger.Passed || (report.RolloutBeam is { } beamRollout && !beamRollout.Ledger.Passed))
        {
            Console.Error.WriteLine(
                "NEGATIVE-REGRET: at least one decision point scored below its greedy choice; see the regret ledger section.");
            return 3;
        }

        return 0;
    }

    // 控制台摘要：英文，便于 CI 日志与终端检索；详细读数在 Markdown 里。
    private static void Print(PriorityModelReport report, string path)
    {
        var invariant = CultureInfo.InvariantCulture;
        var fidelity = report.Fidelity;
        var beam = report.Beam;
        var state = report.State;
        var verdict = report.Verdict;

        Console.WriteLine(string.Create(
            invariant,
            $"fidelity model={fidelity.ModelTotal:0.#} world={fidelity.WorldTotal:0.#} "
            + $"relative={fidelity.RelativeError:+0.0000%;-0.0000%;0.0000%} pass={fidelity.Passed} "
            + $"rows={fidelity.ModelRows}/{fidelity.WorldRows} paired={fidelity.PairedRows}"));
        Console.WriteLine(string.Create(
            invariant,
            $"beam width={beam.Width} epochs={beam.Epochs} branches={beam.Branches} decisions={beam.Decisions.Count} "
            + $"predicted={beam.PredictedTotal:0.#} fight={beam.PredictedFightDamage:0.#} stock={beam.PredictedDotStock:0.#}"));
        Console.WriteLine(string.Create(
            invariant,
            $"state buckets={state.Buckets} entries={state.Entries} "
            + $"gcd={state.Gcd.Accepted}/{state.Gcd.Waits} ({state.Gcd.Acceptance:0.00%}) "
            + $"ogcd={state.Ogcd.Accepted}/{state.Ogcd.Waits} ({state.Ogcd.Acceptance:0.00%}) "
            + $"noBucket={state.Gcd.NoBucket + state.Ogcd.NoBucket} "
            + $"noCandidate={state.Gcd.NoCandidate + state.Ogcd.NoCandidate}"));
        Console.WriteLine(string.Create(
            invariant,
            $"replay expected={report.Baseline.ExpectedDamage:0.#}->{report.Planned.ExpectedDamage:0.#} "
            + $"gain={verdict.ExpectedGainPercent:+0.0000%;-0.0000%;0.0000%} "
            + $"dealt={verdict.DealtGainPercent:+0.0000%;-0.0000%;0.0000%} "
            + $"potency={verdict.PotencyGainPercent:+0.0000%;-0.0000%;0.0000%}"));
        PrintRollout(invariant, "rollout", report.Rollout, report);
        if (report.RolloutBeam is { } beamRollout)
            PrintRollout(invariant, "rollout-beam", beamRollout, report);
        Console.WriteLine(string.Create(
            invariant,
            $"verdict={(verdict.Passed ? "pass" : "fail")} markdown={RepositoryPath.Display(path)}"));
    }

    // 一行 rollout 读数：档位、决策数、平均候选、改动量、增益。
    private static void PrintRollout(
        CultureInfo invariant,
        string label,
        PriorityRolloutOutcome rollout,
        PriorityModelReport report)
    {
        var gain = report.Baseline.ExpectedDamage > 0
            ? (rollout.Reading.ExpectedDamage - report.Baseline.ExpectedDamage) / report.Baseline.ExpectedDamage
            : double.NaN;
        Console.WriteLine(string.Create(
            invariant,
            $"{label} horizon={rollout.Horizon} beam={rollout.BeamWidth} decisions={rollout.GcdDecisions} "
            + $"candidates={rollout.CandidatesOffered} mean={rollout.MeanCandidates:0.##} changed={rollout.ChangedFromGreedy} "
            + $"ogcdFallback={rollout.OgcdFallbacks} expected={rollout.Reading.ExpectedDamage:0.#} "
            + $"gain={gain:+0.0000%;-0.0000%;0.0000%} dealt={(rollout.Reading.DamageDealt / (double)report.Baseline.DamageDealt - 1):+0.0000%;-0.0000%;0.0000%}"));

        // 新档位的读数：oGCD 重解/退兜底的分项与算力账（默认档不打印，保持控制台摘要逐位不变）。
        if (rollout.OgcdDecisions == 0 && rollout.Ledger.IsEmpty)
            return;

        Console.WriteLine(string.Create(
            invariant,
            $"{label}-lanes lanes={rollout.Lanes} ogcdDecisions={rollout.OgcdDecisions} ogcdResolved={rollout.OgcdResolved} "
            + $"ogcdChanged={rollout.OgcdChangedFromGreedy} capacityReject={rollout.OgcdCapacityRejections} "
            + $"resolveMiss={rollout.OgcdResolveMisses} "
            + $"empty={rollout.OgcdEmptyCandidates} greedyDeclined={rollout.OgcdGreedyDeclined} "
            + $"singleSlot={rollout.OgcdSingleSlots} "
            + $"ledger={rollout.Ledger.Count} scored={rollout.Ledger.ScoredCount} "
            + $"unscored={rollout.Ledger.UnscoredCount} negatives={rollout.Ledger.Negatives}"));
        Console.WriteLine(string.Create(
            invariant,
            $"{label}-cost rollouts={rollout.Cost.Rollouts} probes={rollout.Cost.Probes} "
            + $"decisions={rollout.Cost.Decisions} "
            + $"elapsedMs={rollout.Cost.ElapsedMs:0.#} meanMs={rollout.Cost.MeanMs:0.###}"));
    }
}
