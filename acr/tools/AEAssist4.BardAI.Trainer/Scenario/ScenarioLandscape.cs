using AEAssist4.CombatRoutine.Training;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 一次重放用的「尺子」：副本时间轴 + 多目标落点 + DoT 全局相位。
///
/// <para>
/// 学生侧与参考侧必须用同一份：R 的分子与分母量的若不是同一个世界，读数就没有意义
/// （这条链路上原来的错误正是"参考侧在 `FightSchedule.Free` 上量出的分母"）。
/// </para>
/// <para>
/// <see cref="Free"/> 是旧口径（无窗口、单目标、相位 0），不传 landscape 的调用点因此逐位不变；
/// <see cref="Bind"/> 是实战口径：轴来自 `Schedules/&lt;boss-id&gt;.json`，多目标与相位由这条 parse
/// 自己的日志事实推出（哪条 DoT 挂在哪个 actor 上、第一次 DoT 跳在什么时刻），不按副本名硬编码。
/// </para>
/// <para>
/// 这里的几个推导（回填 actor 目标、第二 boss、小怪 actor、相位）与
/// `FidelityFightRunner` 的同名私有实现同一套判据，抄过来是因为那边没有把它们开放成可见的 API
/// （本任务只允许动 `DirectWorldReplay.BindTimelineTargets` 的可见性）。两边判据必须一起改。
/// </para>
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

    /// <summary>实战口径的尺子：轴 + 本条 parse 日志推出来的多目标与 DoT 相位。</summary>
    /// <param name="parse">参考序列；它的 `ActorTarget` 会被回填（幂等，只补 0 的行）。</param>
    /// <param name="name">尺子的名字（轴 id，或 `free`），只用于报告。</param>
    /// <param name="schedule">轴本体（由命令行按 `DefaultFightMap` / 显式 boss id 读出来）。</param>
    /// <param name="scheduleFile">轴文件路径（报告用；`free` 时 null）。</param>
    /// <param name="scheduleHash">轴文件内容哈希（报告用；`free` 时 null）。</param>
    /// <param name="responsePlan">
    /// 这条轴解析出的排班（<see cref="LandscapeSource"/> 从同目录或共享目录的应对轴翻出来）；
    /// null = 没有应对轴，出厂默认。
    /// </param>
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
        // 参考序列是在 `actorTarget` 这一列进 schema 之前生成的：不回填，重放就走不进
        // 「按 actor 分配落点」那条路，`party` 桶里打在小怪身上的动作会全被送进主目标格。
        BackfillActorTargets(parse, log);
        var phase = log.DotTicks.Count == 0 ? 0 : (3_000 - (log.DotTicks[0].AtMs % 3_000)) % 3_000;
        var secondTarget = DirectWorldReplay.NeedsSecondTarget(parse);
        var addTarget = DirectWorldReplay.NeedsAddTarget(parse);
        var secondBossActorId = secondTarget ? PickSecondBoss(parse.BossActorId, log) : 0L;
        var addActors = addTarget ? PickAddActors(parse.BossActorId, secondBossActorId, log) : [];
        // 绑定只在这里做一次，绑后的轴就是尺子本体：学生侧与参考侧拿到的必须是同一份。
        // 原来这里算出了 `bound` 却把 `schedule` 交出去，学生侧世界因此按未绑定的 DataId 自己新建
        // 目标实体（多出一个全程可打的幽灵目标）；`TimelineTargetsBound` 也就成了"报告说绑上了、
        // 世界其实没绑"的唯一证据。参考侧 `DirectWorldReplay.Run` 内部还会再调一次
        // `BindTimelineTargets`，但那一步对已绑定的轴是幂等的（`ObjectId` 非 0 的目标不动，
        // 无改动时返回同一个实例），不会造出第二套实体身份。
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
    /// 与这条轴配对解析出的排班（应对轴命中则为翻出来的那一份，否则出厂默认）。
    ///
    /// <para>
    /// 与生产同一条来源：`BardResponseStore` 按副本轴内容哈希查。默认值刻意是"未命中"，
    /// 于是 `Free()` 与不带轴文件的调用点仍然是出厂排班、逐位不变。
    /// </para>
    /// </summary>
    public ResponsePlanResolution ResponsePlan { get; init; } = ResponsePlanResolution.Default;

    /// <summary>
    /// 轴里按 DataId 声明的目标有没有真的绑到这条跑道铺的格子上。
    ///
    /// <para>
    /// 绑不上时世界会按 DataId 自己新建实体，目标级「可选中区间」于是不落在主目标/第二 boss 上
    /// ——只剩全局窗口生效。这是本次接线的一处已知残差，必须由读取数的人看见，不能当成已接上。
    /// </para>
    /// <para>
    /// 为真时 <see cref="Schedule"/> 里的目标已经带着 `ObjectId`（与参考侧同一批实体身份），
    /// 学生世界与参考世界因此铺的是同一组格子；为假说明这条轴的目标没能落到任何既有实体上。
    /// </para>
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
