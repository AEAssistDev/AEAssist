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
    /// 实战口径的尺子：轴 + 本条 parse 日志推出来的多目标与 DoT 相位。
    /// 绝不就地修改传入的 <paramref name="parse"/>：需要回填的 <c>ActorTarget</c> 通过不可变浅拷贝投影保存，
    /// 以便同一批 parse 在进程内缓存并跨轮安全复用；<paramref name="responsePlan"/> 为 null = 没有应对轴，出厂默认。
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
        // 改为返回浅拷贝新对象（不就地改写 parse.Actions），使 parse 可以跨搜索轮次安全缓存复用。
        var backfillMap = BuildActorTargetMap(log);
        var effectiveParse = BackfillActorTargets(parse, backfillMap);
        var phase = log.DotTicks.Count == 0 ? 0 : (3_000 - (log.DotTicks[0].AtMs % 3_000)) % 3_000;
        var secondTarget = DirectWorldReplay.NeedsSecondTarget(effectiveParse);
        var addTarget = DirectWorldReplay.NeedsAddTarget(effectiveParse);
        var secondBossActorId = secondTarget ? PickSecondBoss(effectiveParse.BossActorId, log) : 0L;
        var addActors = addTarget ? PickAddActors(effectiveParse.BossActorId, secondBossActorId, log) : [];
        // 绑定只在这里做一次，绑后的轴就是尺子本体。交出未绑定的 `schedule` 会让学生侧世界按未绑定的 DataId
        // 自己新建目标实体（多出一个全程可打的幽灵目标）。参考侧内部再绑一次对已绑定的轴是幂等的。
        var bound = DirectWorldReplay.BindTimelineTargets(
            schedule, secondTarget, effectiveParse.BossActorId, secondBossActorId, log.ActorGameIds);
        return new ScenarioLandscape(
            name, bound, phase, secondTarget, addTarget, addActors, secondBossActorId,
            log.ActorGameIds, scheduleFile, scheduleHash)
        {
            TimelineTargetsBound = !ReferenceEquals(bound, schedule),
            ResponsePlan = responsePlan ?? ResponsePlanResolution.Default,
            BossActorId = effectiveParse.BossActorId,
            SourceParse = parse,
            BoundParse = effectiveParse,
            BackfillMap = backfillMap,
        };
    }

    /// <summary>
    /// 在保留同一条 parse 推导出的日志事实（相位、多目标、小怪、ActorTarget 回填投影）的前提下，
    /// 切换到另一份副本轴并仅重新绑定目标表；供轴对轴配对评估消除重复 <see cref="Bind"/> 调用。
    /// </summary>
    public ScenarioLandscape WithSchedule(
        string name,
        FightSchedule schedule,
        string? scheduleFile,
        string? scheduleHash,
        ResponsePlanResolution? responsePlan = null)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        var bound = DirectWorldReplay.BindTimelineTargets(
            schedule, SecondTarget, BossActorId, SecondBossActorId, ActorGameIds);
        return this with
        {
            Name = name,
            Schedule = bound,
            ScheduleFile = scheduleFile,
            ScheduleHash = scheduleHash,
            TimelineTargetsBound = !ReferenceEquals(bound, schedule),
            ResponsePlan = responsePlan ?? ResponsePlanResolution.Default,
        };
    }

    /// <summary>
    /// 返回已应用 <c>ActorTarget</c> 回填投影的只读序列（不修改调用方传入的 <paramref name="parse"/>）。
    /// 当 <paramref name="parse"/> 就是绑定时的原始引用时直接返回预构建投影（零分配）；
    /// 若调用方传入截断副本，则按同一张回填表生成浅拷贝。
    /// </summary>
    internal FflogsReferenceSequence ResolveParse(FflogsReferenceSequence parse)
    {
        if (BoundParse is not null && ReferenceEquals(parse, SourceParse))
            return BoundParse;
        if (BackfillMap is { Count: > 0 })
            return BackfillActorTargets(parse, BackfillMap);
        return parse;
    }

    /// <summary>本条 parse 的主 boss actor id（供 <see cref="WithSchedule"/> 重新绑定目标表使用）。</summary>
    internal int BossActorId { get; init; }

    /// <summary>绑定时的原始 parse 引用，用于热路径零分配命中 <see cref="BoundParse"/>。</summary>
    internal FflogsReferenceSequence? SourceParse { get; init; }

    /// <summary>已回填 <c>ActorTarget</c> 的不可变投影；原 parse 未被修改。</summary>
    public FflogsReferenceSequence? BoundParse { get; init; }

    /// <summary>日志 cast 的 (动作 id, 相对时刻) → 目标 actor 映射，供截断副本按需投影。</summary>
    internal IReadOnlyDictionary<(uint ActionId, long AtMs), long>? BackfillMap { get; init; }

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

    // 构建日志 cast 的 (动作 id, 相对时刻) → 目标 actor 映射。
    private static Dictionary<(uint ActionId, long AtMs), long>? BuildActorTargetMap(FidelityLogData log)
    {
        if (log.Casts.Count == 0)
            return null;

        var byKey = new Dictionary<(uint ActionId, long AtMs), long>(log.Casts.Count);
        for (var index = 0; index < log.Casts.Count; index++)
        {
            var cast = log.Casts[index];
            if (cast.TargetId > 0)
                byKey[(cast.ActionId, cast.AtMs)] = cast.TargetId;
        }

        return byKey.Count == 0 ? null : byKey;
    }

    // 靠 (动作 id, 相对时刻) 生成回填 ActorTarget 后的浅拷贝新对象；若无需补齐则原样返回，绝不就地改写 parse.Actions。
    private static FflogsReferenceSequence BackfillActorTargets(
        FflogsReferenceSequence parse,
        IReadOnlyDictionary<(uint ActionId, long AtMs), long>? byKey)
    {
        if (parse.Actions.Count == 0 || byKey is null || byKey.Count == 0)
            return parse;

        List<FflogsReferenceSequence.ActionRow>? updated = null;
        for (var index = 0; index < parse.Actions.Count; index++)
        {
            var action = parse.Actions[index];
            if (action.ActorTarget != 0 || action.Id is <= 0 or > uint.MaxValue)
                continue;
            if (!byKey.TryGetValue(((uint)action.Id, action.T), out var actorTarget))
                continue;

            updated ??= new List<FflogsReferenceSequence.ActionRow>(parse.Actions);
            updated[index] = action with { ActorTarget = actorTarget };
        }

        return updated is null ? parse : parse with { Actions = updated };
    }
}
