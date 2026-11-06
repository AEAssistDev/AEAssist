using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.BardAI.Trainer.Policy;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>
/// 两层闭环单副本：口径与贪心基线逐项一致（FightSchedule.Free、同 median GCD、同 ProcScript/Seed、
/// 同步长与同帧两次求值、参考侧同参数重放），只把策略侧宿主换成 <see cref="TwoLayerRoutineHost"/>。
/// 这样 R 的差分只来自"决策怎么来"，不来自世界或口径。
/// </summary>
public static class TwoLayerReplicaRunner
{
    /// <summary>对一条 parse 跑两层闭环并与参考重放对比；异常转为 Error，不抛出。</summary>
    public static TwoLayerReplicaReading Run(
        FflogsReferenceSequence parse,
        string set,
        TwoLayerRoutineHost.DirectiveSource? directiveProvider = null)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var reference = ReferenceReading(parse);
        try
        {
            var gcd = ReferenceCadence.MedianGcd(parse.Actions);
            var duration = parse.DurationMs;
            var world = TrainingWorld.Create(pullReady: true, gcdDurationMs: gcd);
            world.SetSchedule(FightSchedule.Free);
            world.SetDotTickPhase(0);
            world.DeclareProcScript(ProcScriptDeriver.Derive(parse.Actions));
            world.DeclareProcSeed(Pi0Constants.ProcSeed);
            var host = new TwoLayerRoutineHost(world);
            if (directiveProvider is not null)
                host.DirectiveProvider = directiveProvider;
            var monitor = new Pi0ViolationMonitor(world, blocked: null);
            var pump = new WorldFramePump(world, host);
            var finished = pump.Run((int)duration, Pi0Constants.StepMs, evaluationsPerStep: 2, onFrame: _ => monitor.Observe());
            monitor.Observe();
            var potency = SumPotency(world.DamageLog);
            var policyActions = Tally(world.DamageLog, host.CastsByGameId);
            return new TwoLayerReplicaReading(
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
                host.FireSubmissions.Values.Sum(),
                host.TargetFallbacks,
                host.DirectiveChanges,
                finished && !world.IsPlayerDead,
                null,
                policyActions,
                reference.Actions);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            return new TwoLayerReplicaReading(set, parse.Rank, parse.DurationMs, reference.Potency, 0, double.NaN,
                0, 0, 0, 0, 0, 0, 0, false, exception.Message, [], reference.Actions);
        }
    }

    // 参考重放：与 GreedyReplicaRunner 同参数，同时产出按动作的拆分（参考侧提交次数取 parse 行数）。
    private static (double Potency, IReadOnlyList<GreedyActionTally> Actions) ReferenceReading(FflogsReferenceSequence parse)
    {
        var result = DirectWorldReplay.Run(
            parse,
            FightSchedule.Free,
            gcdDurationMs: ReferenceCadence.MedianGcd(parse.Actions),
            dotPhaseMs: 0,
            stepMs: Pi0Constants.StepMs,
            procScript: ProcScriptDeriver.Derive(parse.Actions),
            procSeed: Pi0Constants.ProcSeed);
        var casts = new Dictionary<uint, int>();
        foreach (var row in parse.Actions)
        {
            if (row.Kind is not ("gcd" or "ogcd") || row.Id is < 0 or > uint.MaxValue)
                continue;
            var id = (uint)row.Id;
            casts[id] = casts.GetValueOrDefault(id) + 1;
        }

        return (SumPotency(result.DamageLog), Tally(result.DamageLog, casts));
    }

    // 威力合计（DamageLog 的 Potency 之和，与 P2-c 同口径）。
    private static double SumPotency(IReadOnlyList<DiagnosticDamageEvent> log)
    {
        var sum = 0d;
        foreach (var damage in log)
            sum += damage.Potency;
        return sum;
    }

    // 按动作（直伤）或 DoT 状态（DoT）汇总事件数与威力，并并入提交次数；输出按名排序以保证报告确定性。
    private static List<GreedyActionTally> Tally(IReadOnlyList<DiagnosticDamageEvent> log, IReadOnlyDictionary<uint, int> casts)
    {
        var accumulator = new Dictionary<(string Name, bool IsDot), (int Casts, int Events, double Potency)>();
        foreach (var damage in log)
        {
            var id = Convert.ToInt64(damage.SourceId);
            var key = (ActionName(id, damage.IsDot), damage.IsDot);
            var current = accumulator.GetValueOrDefault(key);
            accumulator[key] = (current.Casts, current.Events + 1, current.Potency + damage.Potency);
        }

        foreach (var (id, count) in casts)
        {
            var key = (ActionName(id, isDot: false), false);
            var current = accumulator.GetValueOrDefault(key);
            accumulator[key] = (current.Casts + count, current.Events, current.Potency);
        }

        return accumulator
            .OrderBy(entry => entry.Key.Name, StringComparer.Ordinal)
            .Select(entry => new GreedyActionTally(entry.Key.Name, entry.Key.IsDot, entry.Value.Casts, entry.Value.Events, entry.Value.Potency))
            .ToList();
    }

    // DoT 用状态 id 命名；直伤用技能表里的动作 key，表外回退为 id:编号。
    private static string ActionName(long id, bool isDot)
    {
        if (isDot)
            return id switch
            {
                1200 => "dot:caustic-bite",
                1201 => "dot:stormbite",
                _ => $"dot:{id}",
            };
        if (id >= 0 && id <= uint.MaxValue && SimulatedActionSpecs.TryGetBardActionKey((uint)id, out var key))
            return key;
        return $"id:{id}";
    }
}

