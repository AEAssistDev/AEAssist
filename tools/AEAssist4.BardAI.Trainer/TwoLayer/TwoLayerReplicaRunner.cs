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
        TwoLayerRoutineHost.DirectiveSource? directiveProvider = null,
        Action<TwoLayerRoutineHost>? inspect = null)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var reference = ReferenceReading(parse);
        try
        {
            var gcd = ReferenceCadence.MedianGcd(parse.Actions);
            var duration = parse.DurationMs;
            var world = TrainingWorld.Create(pullReady: true, gcdDurationMs: gcd);
            world.SetSchedule(FightSchedule.Free);
            world.EnableStatusTimeline();
            world.SetDotTickPhase(0);
            world.DeclareProcScript(ProcScriptDeriver.Derive(parse.Actions));
            world.DeclareProcSeed(Pi0Constants.ProcSeed);
            var host = new TwoLayerRoutineHost(world);
            if (directiveProvider is not null)
                host.DirectiveProvider = directiveProvider;
            var monitor = new Pi0ViolationMonitor(world, blocked: null);
            var idle = new CdIdleFrameCounter(world);
            var pump = new WorldFramePump(world, host);
            var finished = pump.Run((int)duration, Pi0Constants.StepMs, evaluationsPerStep: 2,
                onFrame: _ =>
                {
                    monitor.Observe();
                    idle.Observe(Pi0Constants.StepMs);
                });
            monitor.Observe();
            inspect?.Invoke(host);
            var potency = SumPotency(world.DamageLog);
            var policyActions = Tally(world.DamageLog, host.CastsByGameId);
            var windowGcds = BurstWindowGcds(world.DamageLog, world.StatusTimeline);
            var dotUptime = DotUptime(world.DamageLog, duration, world.InvulnerableMs);
            var cdIdle = idle.TotalIdleMs / 1_000d;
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
                reference.Actions,
                windowGcds,
                dotUptime,
                cdIdle);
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

    // 独立 CD 技能的空转次数（代理口径）：每个技能整场最多能放 duration / 复唱 次，减去实际提交次数，只取 >0 部分求和。
    // 这是 KPI idle-aligned（满层时的空闲复唱）的代理：只数"整场能放而没放"的次数，不看每一帧的满层状态。
    private static double CdIdleCasts(IReadOnlyDictionary<uint, int> casts, long durationMs)
    {
        var idle = 0d;
        foreach (var action in CdSkillActions)
        {
            ref readonly var def = ref BardActions.Of(action);
            if (def.RecastMs <= 0)
                continue;
            var possible = durationMs / (double)def.RecastMs;
            var used = casts.GetValueOrDefault(def.CanonicalId);
            var slack = possible - used;
            if (slack > 0)
                idle += slack;
        }

        return idle;
    }

    // 与 `BardKpiIdleCalculator.CdSkillActions` 同一份名单（cd-skill-coverage 的分母来源）。
    private static readonly BardAction[] CdSkillActions =
    [
        BardAction.EmpyrealArrow,
        BardAction.Sidewinder,
        BardAction.HeartbreakShot,
        BardAction.RainOfDeath,
        BardAction.RagingStrikes,
        BardAction.BattleVoice,
        BardAction.RadiantFinale,
        BardAction.Barrage,
        BardAction.WanderersMinuet,
        BardAction.MagesBallad,
        BardAction.ArmysPaeon,
    ];

    // DoT 覆盖率：两条 DoT 的威力合计 / (15 威力每秒 × 可计时长)；可计时长扣掉免疫段（与 BardEpisodeRunner 同口径）。
    private static double DotUptime(IReadOnlyList<DiagnosticDamageEvent> damage, long durationMs, long invulnerableMs)
    {
        var capacityMs = Math.Max(0L, durationMs - invulnerableMs);
        if (capacityMs <= 0)
            return 0d;

        var dotPotency = 0d;
        foreach (var hit in damage)
            if (hit.IsDot)
                dotPotency += hit.Potency;

        return Math.Min(1d, dotPotency / (15d * (capacityMs / 1_000d)));
    }

    // 自身爆发三件（猛者 125 / 战斗之声 141 / 光明神 2964）同时在身的窗内，基础威力 ≥ 600 的 GCD 直伤次数。
    // 窗口由 `StatusTimeline`（施加/刷新/移除）回放得出；与 KPI 的 own-buff-align-share 同一判据（三件同时在身）。
    private const uint RagingStatusId = 125;
    private const uint BattleVoiceStatusId = 141;
    private const uint RadiantFinaleStatusId = 2964;
    private const float WindowHighPotency = 600f;

    private static int BurstWindowGcds(IReadOnlyList<DiagnosticDamageEvent> damage, IReadOnlyList<DiagnosticStatusEvent> timeline)
    {
        var windows = BurstWindows(timeline);
        if (windows.Count == 0)
            return 0;

        var count = 0;
        foreach (var hit in damage)
        {
            if (hit.IsDot || hit.Potency < WindowHighPotency)
                continue;
            if (!BardActions.TryFindByCanonicalId(hit.SourceId, out var action) || !BardActions.Of(action).Tags.HasFlag(BardActionTag.Gcd))
                continue;
            if (BardActions.Of(action).BasePotency < WindowHighPotency)
                continue;
            foreach (var (start, end) in windows)
            {
                if (hit.AtMs >= start && hit.AtMs < end)
                {
                    count++;
                    break;
                }
            }
        }

        return count;
    }

    // 回放时间轴：三件都在身的时段 [起, 止)。任何一件移除即关窗，三件都挂上即开窗。
    private static List<(long Start, long End)> BurstWindows(IReadOnlyList<DiagnosticStatusEvent> timeline)
    {
        var windows = new List<(long Start, long End)>();
        var present = new HashSet<uint>();
        long? openedAt = null;
        foreach (var change in timeline)
        {
            if (change.StatusId is not (RagingStatusId or BattleVoiceStatusId or RadiantFinaleStatusId))
                continue;

            if (change.Change == DiagnosticStatusChange.Removed)
                present.Remove(change.StatusId);
            else
                present.Add(change.StatusId);

            var all = present.Count == 3;
            if (all && openedAt is null)
                openedAt = change.AtMs;
            else if (!all && openedAt is { } start)
            {
                windows.Add((start, change.AtMs));
                openedAt = null;
            }
        }

        return windows;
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

