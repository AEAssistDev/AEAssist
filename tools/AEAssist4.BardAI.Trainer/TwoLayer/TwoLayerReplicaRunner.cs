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
            var windowOgcds = BurstWindowOgcds(world.DamageLog, world.StatusTimeline);
            var dotUptime = DotUptime(world.DamageLog, duration, world.InvulnerableMs);
            var cdIdle = idle.TotalIdleMs / 1_000d;
            var alignShare = OwnBuffAlignShare(world.DamageLog, world.StatusTimeline);
            var windowShortfall = BurstWindowShortfall(world.DamageLog, world.StatusTimeline, duration);
            var windowCount = BurstWindows(world.StatusTimeline).Count;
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
                windowOgcds,
                dotUptime,
                cdIdle,
                idle.FreeIdleCasts,
                idle.AlignedIdleCasts,
                alignShare,
                windowShortfall,
                windowCount);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            return new TwoLayerReplicaReading(set, parse.Rank, parse.DurationMs, reference.Potency, 0, double.NaN,
                0, 0, 0, 0, 0, 0, 0, false, exception.Message, [], reference.Actions, 0, 0);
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

    // 与 KPI 的 PowerfulPotencyThreshold 一致：低于 200 的 oGCD（如碎心 180、九天 130）不计入覆盖。
    private const float WindowOgcdPotency = 200f;

    // 与 KPI burst-window-actions 同口径：开场窗（起点 ≤ 60 秒）不下绝峰箭 / 爆破箭，收尾窗（距结束 ≤ 20 秒）不下这五件。
    private const long WindowOpeningLimitMs = 60_000;
    private const long WindowRushedTailMs = 20_000;

    // 收尾窗里期望各减 1 的 oGCD，顺序与 BardKpiBurstCalculator.RushedReducedKeys 一致。
    private static readonly string[] WindowRushedKeys =
    [
        "barrage",
        "iron-jaws",
        "empyreal-arrow",
        "sidewinder",
        "resonant-arrow",
        "radiant-encore",
    ];

    // 窗内被跟踪的 9 项动作名，顺序固定，便于诊断输出逐位复现。
    private static readonly string[] WindowTrackedKeys =
    [
        "blast-arrow",
        "iron-jaws",
        "apex-arrow",
        "resonant-arrow",
        "radiant-encore",
        "empyreal-arrow",
        "sidewinder",
        "barrage",
        "heartbreak-shot+rain-of-death",
    ];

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

    // 同窗内基础威力 ≥ 200 的 oGCD 次数（与 KPI 的 buff-covered-ogcds 同阈值）。
    private static int BurstWindowOgcds(IReadOnlyList<DiagnosticDamageEvent> damage, IReadOnlyList<DiagnosticStatusEvent> timeline)
    {
        var windows = BurstWindows(timeline);
        if (windows.Count == 0)
            return 0;

        var count = 0;
        foreach (var hit in damage)
        {
            if (hit.IsDot || hit.Potency < WindowOgcdPotency)
                continue;
            if (!BardActions.TryFindByCanonicalId(hit.SourceId, out var action)
                || !BardActions.Of(action).Tags.HasFlag(BardActionTag.Ogcd)
                || BardActions.Of(action).BasePotency < WindowOgcdPotency)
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

    // 与 KPI burst-window-actions 同口径的短缺总数：每个窗按时段给一份 9 项期望，动作没打够的部分累加；超出的不算。
    private static int BurstWindowShortfall(
        IReadOnlyList<DiagnosticDamageEvent> damage,
        IReadOnlyList<DiagnosticStatusEvent> timeline,
        long durationMs)
    {
        var windows = BurstWindows(timeline);
        if (windows.Count == 0)
            return 0;

        var shortfall = 0;
        foreach (var (start, end) in windows)
        {
            var counts = EmptyWindowCounts();
            foreach (var hit in damage)
            {
                if (hit.IsDot || hit.AtMs < start || hit.AtMs >= end)
                    continue;
                if (!BardActions.TryFindByCanonicalId(hit.SourceId, out var action))
                    continue;
                if (TryWindowKey(action, out var key))
                    counts[key]++;
            }

            var expected = ExpectedWindowActions(start <= WindowOpeningLimitMs, durationMs - start <= WindowRushedTailMs);
            foreach (var pair in expected)
                shortfall += Math.Max(0, pair.Value - counts[pair.Key]);
        }

        return shortfall;
    }

    // 9 项动作的窗内计数，先全部铺 0："没打"与"没有这一行"必须是两件事。
    private static Dictionary<string, int> EmptyWindowCounts()
    {
        var counts = new Dictionary<string, int>(WindowTrackedKeys.Length, StringComparer.Ordinal);
        for (var index = 0; index < WindowTrackedKeys.Length; index++)
            counts[WindowTrackedKeys[index]] = 0;
        return counts;
    }

    // 契约的窗内期望 + 两条豁免（开场 / 收尾），逐项下限 0。
    private static Dictionary<string, int> ExpectedWindowActions(bool opening, bool rushed)
    {
        var expected = EmptyWindowCounts();
        expected["blast-arrow"] = 1;
        expected["iron-jaws"] = 1;
        expected["apex-arrow"] = 1;
        expected["resonant-arrow"] = 1;
        expected["radiant-encore"] = 1;
        expected["empyreal-arrow"] = 1;
        expected["sidewinder"] = 1;
        expected["barrage"] = 1;
        expected["heartbreak-shot+rain-of-death"] = 3;

        if (opening)
        {
            expected["apex-arrow"] = 0;
            expected["blast-arrow"] = 0;
        }

        if (rushed)
        {
            for (var index = 0; index < WindowRushedKeys.Length; index++)
                expected[WindowRushedKeys[index]] = Math.Max(0, expected[WindowRushedKeys[index]] - 1);
        }

        return expected;
    }

    // 动作 → 窗内跟踪名；不在表里的动作（歌 / DoT GCD / 填充）一律 false。
    private static bool TryWindowKey(BardAction action, out string key)
    {
        switch (action)
        {
            case BardAction.BlastArrow: key = "blast-arrow"; return true;
            case BardAction.IronJaws: key = "iron-jaws"; return true;
            case BardAction.ApexArrow: key = "apex-arrow"; return true;
            case BardAction.ResonantArrow: key = "resonant-arrow"; return true;
            case BardAction.RadiantEncore: key = "radiant-encore"; return true;
            case BardAction.EmpyrealArrow: key = "empyreal-arrow"; return true;
            case BardAction.Sidewinder: key = "sidewinder"; return true;
            case BardAction.Barrage: key = "barrage"; return true;
            case BardAction.HeartbreakShot:
            case BardAction.RainOfDeath:
                key = "heartbreak-shot+rain-of-death";
                return true;
            default:
                key = string.Empty;
                return false;
        }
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

    // own-buff-align-share：基础威力 ≥ 600 的 GCD 直伤里，落在猛者（125）窗内的威力占比（与 KPI 同口径，按伤害威力加权）。
    private static double OwnBuffAlignShare(IReadOnlyList<DiagnosticDamageEvent> damage, IReadOnlyList<DiagnosticStatusEvent> timeline)
    {
        var windows = StatusWindows(timeline, RagingStatusId);
        var total = 0d;
        var covered = 0d;
        foreach (var hit in damage)
        {
            if (hit.IsDot || hit.Potency < WindowHighPotency)
                continue;
            if (!BardActions.TryFindByCanonicalId(hit.SourceId, out var action)
                || !BardActions.Of(action).Tags.HasFlag(BardActionTag.Gcd)
                || BardActions.Of(action).BasePotency < WindowHighPotency)
                continue;

            total += hit.Potency;
            foreach (var (start, end) in windows)
            {
                if (hit.AtMs >= start && hit.AtMs < end)
                {
                    covered += hit.Potency;
                    break;
                }
            }
        }

        return total > 0d ? covered / total : 0d;
    }

    // 单个状态在身的时段 [起, 止)。
    private static List<(long Start, long End)> StatusWindows(IReadOnlyList<DiagnosticStatusEvent> timeline, uint statusId)
    {
        var windows = new List<(long Start, long End)>();
        long? openedAt = null;
        foreach (var change in timeline)
        {
            if (change.StatusId != statusId)
                continue;

            if (change.Change == DiagnosticStatusChange.Removed)
            {
                if (openedAt is { } start)
                {
                    windows.Add((start, change.AtMs));
                    openedAt = null;
                }
            }
            else
            {
                openedAt ??= change.AtMs;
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

