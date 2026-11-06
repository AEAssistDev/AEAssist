using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// P2-c 闭环推演：口径同 π₀（<see cref="Pi0ClosedLoop.RunReplica"/>）——FightSchedule.Free、同 median GCD、
/// 由日志推出的 ProcScript 与 <see cref="Pi0Constants.ProcSeed"/>、步长 <see cref="Pi0Constants.StepMs"/>、同帧求值两次。
/// R = 策略威力 / 同副本参考威力（参考威力用 <see cref="Pi0ClosedLoop.ReferencePotency"/>）。
/// 窗口时刻取自参考 parse 的 Raging Strikes（<see cref="LearnedLabelSyncPoint.WindowAt"/>，与标签同源），属于时间线读数而非世界内量，已在报告中声明。
/// </summary>
public static class LearnedPolicyClosedLoop
{
    /// <summary>单副本闭环：策略驱动同一条日志的世界，跑满 parse.DurationMs。</summary>
    public static LearnedPolicyReplicaReading RunReplica(
        FflogsReferenceSequence parse,
        string set,
        LearnedPolicyModel model,
        LearnedPolicyCandidateVocabulary vocabulary)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(vocabulary);
        var reference = ReferenceReading(parse);
        try
        {
            var gcd = DecisionDatasetRunner.MedianGcd(parse.Actions);
            var rows = PrefixReplay.SortedRows(parse);
            var duration = parse.DurationMs;
            var world = TrainingWorld.Create(pullReady: true, gcdDurationMs: gcd);
            world.SetSchedule(FightSchedule.Free);
            world.SetDotTickPhase(0);
            world.DeclareProcScript(ProcScriptDeriver.Derive(parse.Actions));
            world.DeclareProcSeed(Pi0Constants.ProcSeed);
            var host = new LearnedPolicyRotationHost(world, model, vocabulary, t => ContextAt(rows, t, duration));
            var monitor = new Pi0ViolationMonitor(world, blocked: null);
            var pump = new WorldFramePump(world, host);
            var finished = pump.Run((int)duration, Pi0Constants.StepMs, evaluationsPerStep: 2, onFrame: _ => monitor.Observe());
            monitor.Observe();
            var potency = SumPotency(world.DamageLog);
            var nonAoe = AoeDamageFilter.NonAoePotency(world.DamageLog);
            var completed = finished && !world.IsPlayerDead;
            return new LearnedPolicyReplicaReading(
                set,
                parse.Rank,
                duration,
                reference.Potency,
                potency,
                reference.Potency > 0 ? potency / reference.Potency : double.NaN,
                monitor.Gcd,
                monitor.Ogcd,
                monitor.Violations,
                host.NoneChoices,
                completed,
                null,
                reference.NonAoePotency,
                nonAoe,
                reference.NonAoePotency > 0 ? nonAoe / reference.NonAoePotency : double.NaN);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            return new LearnedPolicyReplicaReading(set, parse.Rank, parse.DurationMs, reference.Potency, 0, double.NaN, 0, 0, 0, 0, false, exception.Message,
                reference.NonAoePotency, 0, double.NaN);
        }
    }

    // 参考重放（与 Pi0ClosedLoop.ReferencePotency 同参数）：同时给出全部威力与非 AoE 威力。两侧共用同一结算口径（世界逐事件，AoE 单体）。
    private static (double Potency, double NonAoePotency) ReferenceReading(FflogsReferenceSequence parse)
    {
        var result = DirectWorldReplay.Run(
            parse,
            FightSchedule.Free,
            gcdDurationMs: DecisionDatasetRunner.MedianGcd(parse.Actions),
            dotPhaseMs: 0,
            stepMs: Pi0Constants.StepMs,
            procScript: ProcScriptDeriver.Derive(parse.Actions),
            procSeed: Pi0Constants.ProcSeed);
        return (SumPotency(result.DamageLog), AoeDamageFilter.NonAoePotency(result.DamageLog));
    }

    // 时刻 t 的上下文：所属（或之后最近的）Raging Strikes 窗口 + 窗内剩余 GCD 决策数。
    internal static LearnedLabelCutContext ContextAt(IReadOnlyList<FflogsReferenceSequence.ActionRow> rows, long t, long duration)
    {
        var window = LearnedLabelSyncPoint.WindowAt(rows, t, duration);
        var gcds = 0;
        if (window.Found)
        {
            foreach (var row in rows)
            {
                if (row.T >= t && row.T < window.EndMs && LearnedCeilingStateSelector.IsDecision(row))
                    gcds++;
            }
        }

        return new LearnedLabelCutContext(window, duration, gcds);
    }

    /// <summary>威力合计（DamageLog 的 Potency 之和，与 π₀ 口径相同）。</summary>
    public static double SumPotency(IReadOnlyList<DiagnosticDamageEvent> log)
    {
        var sum = 0d;
        foreach (var damage in log)
            sum += damage.Potency;
        return sum;
    }
}
