using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// π₀ 闭环推演：在 <see cref="TrainingWorld"/> 上用 <see cref="WorldFramePump"/> 驱动 <see cref="Pi0RotationHost"/>。
/// 副本模式（<see cref="RunReplica"/>）与参考重放同世界：FightSchedule.Free、同 median GCD、同 ProcScript（由日志推出）与 ProcSeed；
/// 因此逐副本的威力比 R 是同条件对照。场景模式（<see cref="RunScenario"/>）只看合法性（完赛、违规）。
/// </summary>
public static class Pi0ClosedLoop
{
    /// <summary>selection 场景未给时长时的默认值（与 <see cref="EpisodeOptions"/> 的 150 s 一致）。</summary>
    public const int DefaultScenarioDurationMs = 150_000;

    /// <summary>参考重放的威力（DamageLog 的 Potency 之和）。与 π₀ 侧 <see cref="SumPotency"/> 同口径。</summary>
    public static double ReferencePotency(FflogsReferenceSequence parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var result = DirectWorldReplay.Run(
            parse,
            FightSchedule.Free,
            gcdDurationMs: DecisionDatasetRunner.MedianGcd(parse.Actions),
            dotPhaseMs: 0,
            stepMs: Pi0Constants.StepMs,
            procScript: ProcScriptDeriver.Derive(parse.Actions),
            procSeed: Pi0Constants.ProcSeed);
        return SumPotency(result.DamageLog);
    }

    /// <summary>参考重放按动作（DamageLog.SourceId）的威力分解。</summary>
    public static Dictionary<uint, double> ReferenceByAction(FflogsReferenceSequence parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var result = DirectWorldReplay.Run(
            parse,
            FightSchedule.Free,
            gcdDurationMs: DecisionDatasetRunner.MedianGcd(parse.Actions),
            dotPhaseMs: 0,
            stepMs: Pi0Constants.StepMs,
            procScript: ProcScriptDeriver.Derive(parse.Actions),
            procSeed: Pi0Constants.ProcSeed);
        return PotencyByAction(result.DamageLog);
    }

    /// <summary>按动作汇总威力（SourceId 为动作 id，DoT 为状态 id）。</summary>
    public static Dictionary<uint, double> PotencyByAction(IReadOnlyList<DiagnosticDamageEvent> log)
    {
        var map = new Dictionary<uint, double>();
        foreach (var damage in log)
            map[damage.SourceId] = map.GetValueOrDefault(damage.SourceId) + damage.Potency;
        return map;
    }

    /// <summary>单副本闭环：π₀ 驱动同一条日志的世界，跑满 parse.DurationMs。</summary>
    public static Pi0ReplicaReading RunReplica(
        Pi0ParseEntry entry,
        Pi0Model model,
        IDictionary<uint, double>? pi0ByAction = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(model);
        var parse = entry.Sequence;
        var reference = ReferencePotency(parse);
        try
        {
            var gcd = DecisionDatasetRunner.MedianGcd(parse.Actions);
            var world = TrainingWorld.Create(pullReady: true, gcdDurationMs: gcd);
            world.SetSchedule(FightSchedule.Free);
            world.SetDotTickPhase(0);
            world.DeclareProcScript(ProcScriptDeriver.Derive(parse.Actions));
            world.DeclareProcSeed(Pi0Constants.ProcSeed);
            var host = new Pi0RotationHost(world, model, parse.DurationMs);
            var monitor = new Pi0ViolationMonitor(world, blocked: null);
            var pump = new WorldFramePump(world, host);
            var finished = pump.Run((int)parse.DurationMs, Pi0Constants.StepMs, evaluationsPerStep: 2, onFrame: _ => monitor.Observe());
            monitor.Observe();
            var potency = SumPotency(world.DamageLog);
            if (pi0ByAction is not null)
            {
                foreach (var (action, value) in PotencyByAction(world.DamageLog))
                    pi0ByAction[action] = (pi0ByAction.TryGetValue(action, out var previous) ? previous : 0d) + value;
            }
            var completed = finished && !world.IsPlayerDead;
            return new Pi0ReplicaReading(
                entry.Set,
                parse.Rank,
                parse.DurationMs,
                reference,
                potency,
                reference > 0 ? potency / reference : double.NaN,
                monitor.Gcd,
                monitor.Ogcd,
                monitor.Violations,
                host.NoneChoices,
                completed,
                null);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            return new Pi0ReplicaReading(entry.Set, parse.Rank, parse.DurationMs, reference, 0, double.NaN, 0, 0, 0, 0, false, exception.Message);
        }
    }

    /// <summary>单场景闭环（合法性）：同一份 π₀ 模型，场景的时间轴与禁用判据。</summary>
    public static Pi0SelectionReading RunScenario(EpisodeScenario scenario, Pi0Model model)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(model);
        try
        {
            var schedule = scenario.Schedule ?? FightSchedule.Free;
            var duration = scenario.DurationMs ?? DefaultScenarioDurationMs;
            var world = TrainingWorld.Create(pullReady: true);
            world.SetSchedule(schedule);
            if (scenario.ProcScript is { } script)
                world.DeclareProcScript(script);
            var host = new Pi0RotationHost(world, model, duration, scenario.IsBlocked);
            var monitor = new Pi0ViolationMonitor(world, scenario.IsBlocked);
            var pump = new WorldFramePump(world, host);
            var finished = pump.Run(duration, Pi0Constants.StepMs, evaluationsPerStep: 2, onFrame: _ => monitor.Observe());
            monitor.Observe();
            return new Pi0SelectionReading(
                scenario.Name,
                finished && !world.IsPlayerDead,
                monitor.Gcd,
                monitor.Ogcd,
                monitor.Violations,
                SumPotency(world.DamageLog),
                host.NoneChoices,
                null);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            return new Pi0SelectionReading(scenario.Name, false, 0, 0, 0, 0, 0, exception.Message);
        }
    }

    private static double SumPotency(IReadOnlyList<DiagnosticDamageEvent> log)
    {
        var sum = 0d;
        foreach (var damage in log)
            sum += damage.Potency;
        return sum;
    }
}
