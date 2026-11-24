using AEAssist4.CombatRoutine.Training;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 一次重放用的「尺子」：副本时间轴 + 多目标落点 + DoT 全局相位。学生侧与参考侧必须用同一份——
/// 分子与分母量的若不是同一个世界，读数就没有意义。
/// <see cref="Free"/> 是旧口径（无窗口、单目标、相位 0），不传 landscape 的调用点因此逐位不变；<see cref="Bind"/>
/// 是实战口径：轴来自 `Schedules/&lt;boss-id&gt;.json`，多目标与相位由这条 parse 自己的日志事实推出，不按副本名硬编码。
/// 这里的几个推导与 `FidelityFightRunner` 的同名私有实现同一套判据（那边没开放成 API），两边必须一起改。
/// </summary>
public sealed record ScenarioLandscape(
    string Name,
    FightSchedule Schedule,
    long DotPhaseMs,
    bool SecondTarget,
    bool AddTarget,
    IReadOnlyList<long> AddActors,
    long SecondBossActorId,
    IReadOnlyDictionary<long, uint> ActorGameIds,
    string? ScheduleFile,
    string? ScheduleHash)
{
    /// <summary>没有 actor↔gameID 证据时用的空表：`BindTimelineTargets` 见到空表原样返回轴。</summary>
    private static readonly IReadOnlyDictionary<long, uint> EmptyGameIds = new Dictionary<long, uint>();

    /// <summary>旧口径的尺子：全程可打、单目标、DoT 相位 0。不传 landscape 时走这一份。</summary>
    public static ScenarioLandscape Free() =>
        new("free", FightSchedule.Free, 0, false, false, [], 0, EmptyGameIds, null, null);

    /// <summary>
    /// 实战口径的尺子：轴 + 本条 parse 日志推出来的多目标与 DoT 相位。<paramref name="parse"/> 的 `ActorTarget`
    /// 会被回填（幂等，只补 0 的行）；<paramref name="responsePlan"/> 为 null = 没有应对轴，出厂默认。
    /// </summary>
    public static ScenarioLandscape Bind(
        FflogsReferenceSequence parse,
        string name,
        FightSchedule schedule,
        string? scheduleFile,
        string? scheduleHash,
        ResponsePlanResolution? responsePlan = null)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(schedule);

        var log = FidelityLogEvents.Load(RepositoryRoot.ArtifactParent, parse);
        // 参考序列是在 `actorTarget` 这一列进 schema 之前生成的：不回填，`party` 桶里打在小怪身上的动作会全被送进主目标格。
        BackfillActorTargets(parse, log);
        var phase = log.DotTicks.Count == 0 ? 0 : (3_000 - (log.DotTicks[0].AtMs % 3_000)) % 3_000;
        var secondTarget = DirectWorldReplay.NeedsSecondTarget(parse);
        var addTarget = DirectWorldReplay.NeedsAddTarget(parse);
        var secondBossActorId = secondTarget ? PickSecondBoss(parse.BossActorId, log) : 0L;
        var addActors = addTarget ? PickAddActors(parse.BossActorId, secondBossActorId, log) : [];
        // 绑定只在这里做一次，绑后的轴就是尺子本体。交出未绑定的 `schedule` 会让学生侧世界按未绑定的 DataId
        // 自己新建目标实体（多出一个全程可打的幽灵目标）。参考侧内部再绑一次对已绑定的轴是幂等的。
        var bound = DirectWorldReplay.BindTimelineTargets(
            schedule, secondTarget, parse.BossActorId, secondBossActorId, log.ActorGameIds);
        return new ScenarioLandscape(
            name, bound, phase, secondTarget, addTarget, addActors, secondBossActorId,
            log.ActorGameIds, scheduleFile, scheduleHash)
        {
            TimelineTargetsBound = !ReferenceEquals(bound, schedule),
            ResponsePlan = responsePlan ?? ResponsePlanResolution.Default,
        };
    }

    /// <summary>
    /// 与这条轴配对解析出的排班（应对轴命中则为翻出来的那一份，否则出厂默认）。默认值刻意是"未命中"，
    /// 于是 <see cref="Free"/> 与不带轴文件的调用点仍是出厂排班、逐位不变。
    /// </summary>
    public ResponsePlanResolution ResponsePlan { get; init; } = ResponsePlanResolution.Default;

    /// <summary>
    /// 轴里按 DataId 声明的目标有没有真的绑到这条跑道铺的格子上。绑不上时世界会按 DataId 自己新建实体，
    /// 目标级「可选中区间」于是不落在主目标/第二 boss 上，只剩全局窗口生效；这是接线留下的已知残差，
    /// 读这几个数的人必须看见。为真时 <see cref="Schedule"/> 里的目标已带 `ObjectId`（与参考侧同一批实体身份）。
    /// </summary>
    public bool TimelineTargetsBound { get; init; }

    // 第二 boss：日志里 DoT 窗口数最多的非主 boss actor；同数取 id 小者（与 FidelityFightRunner 同判据）。
    private static long PickSecondBoss(long mainBossActorId, FidelityLogData log)
    {
        var bosses = new HashSet<long>(log.BossActorIds);
        var counts = new Dictionary<long, int>();
        for (var index = 0; index < log.DotWindows.Count; index++)
        {
            var targetId = log.DotWindows[index].TargetId;
            if (targetId == mainBossActorId || targetId <= 0 || !bosses.Contains(targetId))
                continue;
            counts[targetId] = counts.GetValueOrDefault(targetId) + 1;
        }

        var ranked = Rank(counts);
        return ranked.Count == 0 ? 0L : ranked[0].Key;
    }

    // 小怪格：窗口数最多的前 N 个非主 boss actor（N = 世界的小怪格数）；同数取 id 小者。
    private static long[] PickAddActors(long mainBossActorId, long secondBossActorId, FidelityLogData log)
    {
        var bosses = new HashSet<long>(log.BossActorIds);
        var counts = new Dictionary<long, int>();
        for (var index = 0; index < log.DotWindows.Count; index++)
        {
            var targetId = log.DotWindows[index].TargetId;
            if (targetId == mainBossActorId || targetId <= 0 || targetId == secondBossActorId)
                continue;
            // 第二 boss 的窗口按 actor 分派，不能再当小怪。
            if (bosses.Contains(targetId))
                continue;
            counts[targetId] = counts.GetValueOrDefault(targetId) + 1;
        }

        var ranked = Rank(counts);
        var take = Math.Min(ranked.Count, TrainingWorld.AddTargetObjectIds.Length);
        var actors = new long[take];
        for (var index = 0; index < take; index++)
            actors[index] = ranked[index].Key;
        return actors;
    }

    // 按 (窗口数降序, actor id 升序) 排序：次键用 id 才能让同一份日志两跑之间的落点分配可复现。
    private static List<KeyValuePair<long, int>> Rank(Dictionary<long, int> counts)
    {
        var ranked = new List<KeyValuePair<long, int>>(counts);
        ranked.Sort(static (left, right) => left.Value != right.Value
            ? right.Value.CompareTo(left.Value)
            : left.Key.CompareTo(right.Key));
        return ranked;
    }

    // 靠 (动作 id, 相对时刻) 把日志 cast 的真实目标 actor 回填进参考序列；已带值的行不动。
    private static void BackfillActorTargets(FflogsReferenceSequence parse, FidelityLogData log)
    {
        if (parse.Actions.Count == 0 || log.Casts.Count == 0)
            return;

        var byKey = new Dictionary<(uint ActionId, long AtMs), long>(log.Casts.Count);
        for (var index = 0; index < log.Casts.Count; index++)
        {
            var cast = log.Casts[index];
            if (cast.TargetId > 0)
                byKey[(cast.ActionId, cast.AtMs)] = cast.TargetId;
        }

        if (byKey.Count == 0)
            return;

        for (var index = 0; index < parse.Actions.Count; index++)
        {
            var action = parse.Actions[index];
            if (action.ActorTarget != 0 || action.Id is <= 0 or > uint.MaxValue)
                continue;
            if (byKey.TryGetValue(((uint)action.Id, action.T), out var actorTarget))
                parse.Actions[index] = action with { ActorTarget = actorTarget };
        }
    }
}
