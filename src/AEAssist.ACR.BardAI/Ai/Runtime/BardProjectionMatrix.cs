namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **一个未知项按用途分成哪一档**（计划 §5.1 第二条硬要求）。
///
/// <para>
/// 计划原文："未知项按用途分类：决定合法性/安全的未知 → 不提交相关动作；仅影响估值的未知 →
/// 显式估计/区间并报告，不能凭一个次要未知把全旋转永久禁用。**具体分类必须是表**，
/// 不留给执行模型猜。"
/// </para>
/// <para>
/// 所以每一行字段在 <see cref="BardProjectionMatrix"/> 里都必须标一档，而这个枚举就是那两档。
/// 判定层不读它（判定读的是状态本身的 `PlanFactStamp` 与"字段在不在"），它服务的是
/// **读数与门禁测试**：让"这个缺口会挡住动作"与"这个缺口只会让估值变粗"成为可断言的分类，
/// 而不是靠读代码猜。五列的散文描述在 `docs/contracts/brd-projection-v1.md`。
/// </para>
/// </summary>
public enum BardProjectionUse : byte
{
    /// <summary>
    /// 决定合法性/安全：缺了它就**不许提交相关动作**。例如"还有没有复唱层数"——
    /// 不知道就别按，比少按一次糟得多。
    /// </summary>
    Legality = 0,

    /// <summary>
    /// 只影响估值：缺了它旋转照转，只是这一项按保守值估并**如实报告**。
    /// 例如"目标的碰撞箱半径"——今天没有任何判定读它。
    /// </summary>
    Valuation = 1,
}

/// <summary>这一行字段的**已知性来源**：填得进去是因为读到了什么。</summary>
public enum BardProjectionProvenance : byte
{
    /// <summary>直接来自当帧契约字段。读不到就留未知，不猜。</summary>
    Observed = 0,

    /// <summary>由观测量派生（例如"下一层充能到期" = `NowMs` + 剩余量）。</summary>
    Derived = 1,

    /// <summary>
    /// **今天没有任何生产者**：帧契约里没有这个量，或状态字段还没有写入点。
    /// 这一档是最重要的读数——它说的是"这个维度现在结构上量不到"，
    /// 而不是"这一帧恰好没读到"。
    /// </summary>
    Absent = 2,
}

/// <summary>
/// **投影字段矩阵的一行**：字段名 + 最低清单的哪一组 + 已知性来源 + 用途分档。
///
/// <para>
/// <b>为什么这里没有五列的散文。</b> 计划 §5.1 要求每个字段写五列（来源 / 单位与时间域 /
/// 已知性 / 失效条件 / 消费者）。那五列是**给人读的**，而代码里的中文字面量在本仓是编译错误
/// （`AEAS0001`：字符串字面量不得包含中文，文案一律走 i18n）。所以分工是：
/// </para>
/// <list type="bullet">
/// <item><description>五列的散文在 `docs/contracts/brd-projection-v1.md`，逐字段一节；</description></item>
/// <item><description>本表只留**机器可核对**的四件事：字段名、属于哪一组、已知性来源、用途分档。
/// 它们支撑门禁断言"五组都覆盖了""哪些维度是结构上量不到的""分档表不是空的"。</description></item>
/// </list>
/// <para>
/// 两边同步靠字段名：文档每节的标题就是这里的 <see cref="Name"/>，逐字相同。
/// </para>
/// </summary>
public readonly record struct BardProjectionField(
    // 字段名（与 `PlannerState` / `BardState` 上的成员同名，便于 grep 对照）。
    string Name,
    // 最低清单的哪一组（下标进 `BardProjectionMatrix.Groups`）。
    int Group,
    // 已知性来源。
    BardProjectionProvenance Provenance,
    // 用途分档：缺了它会不会挡住动作。
    BardProjectionUse Use);

/// <summary>
/// **投影字段矩阵**：计划 §5.1 的最低清单五组，逐项一行。
///
/// <para>
/// 顺序不是"源码顺序"而是**清单顺序**：① GCD/复唱/动画锁/在途 ② 自身状态与量谱
/// ③ 目标实例 ④ 队友 buff / 玩家控制 / 义务 / timeline ⑤ source loss / 缺口 / cutoff / epoch。
/// 门禁测试按组数数，所以调顺序必须同时改测试。
/// </para>
/// <para>
/// <b>这张表里没有"猜出来的"行。</b> 填不进去的字段一律标 <see cref="BardProjectionProvenance.Absent"/>，
/// 而投影在那条路径上留下的是 `PlannerClock.UnknownMs`、`-1`、`0 层 + 未知戳`
/// 或"字段根本不在表里"——**没有一处是"看起来合理的默认值"**。
/// </para>
/// </summary>
public static class BardProjectionMatrix
{
    /// <summary>字段名：GCD 剩余。</summary>
    public const string GcdRemainingMs = "GcdRemainingMs";

    /// <summary>字段名：GCD 单槽时长。</summary>
    public const string GcdDurationMs = "GcdDurationMs";

    /// <summary>字段名：动画锁剩余。</summary>
    public const string AnimationLockRemainingMs = "AnimationLockRemainingMs";

    /// <summary>字段名：复唱组层数。</summary>
    public const string RecastGroupCharges = "RecastGroups[].Charges";

    /// <summary>字段名：复唱组下一层到期。</summary>
    public const string RecastGroupNextChargeAtMs = "RecastGroups[].NextChargeAtMs";

    /// <summary>字段名：在途动作表。</summary>
    public const string InFlight = "InFlight[]";

    /// <summary>字段名：读条。</summary>
    public const string Cast = "CastActionId/CastRemainingMs";

    /// <summary>字段名：自身状态表。</summary>
    public const string SelfStatuses = "SelfStatuses[]";

    /// <summary>字段名：当前歌。</summary>
    public const string ActiveSong = "ActiveSong";

    /// <summary>字段名：歌剩余。</summary>
    public const string SongRemainingMs = "SongRemainingMs";

    /// <summary>字段名：诗心与灵魂之声。</summary>
    public const string Resources = "Repertoire/SoulVoice";

    /// <summary>字段名：Coda。</summary>
    public const string Coda = "CodaMage/CodaArmy/CodaWanderer";

    /// <summary>字段名：Muse/Ethos。</summary>
    public const string MuseEthos = "MuseStacks/MuseRemainingMs/EthosStacks/EthosRemainingMs";

    /// <summary>字段名：全局 proc 相位。</summary>
    public const string GlobalProcTicks = "GlobalProcTicks";

    /// <summary>字段名：目标身份。</summary>
    public const string EnemyIdentity = "Enemies[].Identity";

    /// <summary>字段名：目标可选中。</summary>
    public const string EnemyTargetable = "Enemies[].IsTargetable";

    /// <summary>字段名：目标 HP。</summary>
    public const string EnemyHp = "Enemies[].Hp/MaxHp/HasKnownHp";

    /// <summary>字段名：目标距离。</summary>
    public const string EnemyDistance = "Enemies[].DistanceMilliYalms";

    /// <summary>字段名：目标碰撞箱。</summary>
    public const string EnemyHitbox = "Enemies[].HitboxRadiusMilliYalms";

    /// <summary>字段名：目标身上两条 DoT。</summary>
    public const string EnemyDots = "Enemies[].DotSlots";

    /// <summary>字段名：队友 buff 相位。</summary>
    public const string PartyBuffs = "PartyBuffActive/NextPartyBuffMs";

    /// <summary>字段名：玩家控制约束。</summary>
    public const string Constraints = "Constraints";

    /// <summary>字段名：义务。</summary>
    public const string Obligations = "Obligations[]";

    /// <summary>字段名：时间轴事件。</summary>
    public const string TimelineEvents = "TimelineEvents[]";

    /// <summary>字段名：阶段。</summary>
    public const string Phase = "Phase";

    /// <summary>字段名：版本四元组。</summary>
    public const string Versions = "Versions";

    /// <summary>字段名：会话 epoch 与采样代次。</summary>
    public const string SessionEpoch = "RuntimeSessionId/SamplerGeneration";

    /// <summary>字段名：事件缺口。</summary>
    public const string HistoryCutoffMs = "HistoryCutoffMs";

    /// <summary>五组最低清单的组名，按计划里的顺序（下标与 <see cref="BardProjectionField.Group"/> 对应）。</summary>
    public static IReadOnlyList<string> Groups { get; } =
    [
        "gcd-and-recast",
        "self-statuses-and-gauge",
        "target-instances",
        "party-controls-obligations-timeline",
        "provenance-and-gaps",
    ];

    private const int GroupGcd = 0;
    private const int GroupSelf = 1;
    private const int GroupTarget = 2;
    private const int GroupEnvironment = 3;
    private const int GroupProvenance = 4;

    private static readonly BardProjectionField[] Table =
    [
        // ---- (1) GCD base and speed, recast groups, animation lock, queued and in-flight ----
        new(GcdRemainingMs, GroupGcd, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        // 单槽时长：帧报了就用帧的，没报保留模型常数（技能速度的保守近似，不是"缺值读成 0"）。
        new(GcdDurationMs, GroupGcd, BardProjectionProvenance.Derived, BardProjectionUse.Valuation),
        new(AnimationLockRemainingMs, GroupGcd, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(RecastGroupCharges, GroupGcd, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(RecastGroupNextChargeAtMs, GroupGcd, BardProjectionProvenance.Derived, BardProjectionUse.Legality),
        new(InFlight, GroupGcd, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(Cast, GroupGcd, BardProjectionProvenance.Observed, BardProjectionUse.Legality),

        // ---- (2) self statuses, song, song timing, Muse/Ethos, Coda, resources and procs ----
        new(SelfStatuses, GroupSelf, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(ActiveSong, GroupSelf, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(SongRemainingMs, GroupSelf, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(Resources, GroupSelf, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(Coda, GroupSelf, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(MuseEthos, GroupSelf, BardProjectionProvenance.Absent, BardProjectionUse.Valuation),
        new(GlobalProcTicks, GroupSelf, BardProjectionProvenance.Absent, BardProjectionUse.Valuation),

        // ---- (3) per-target identity, lifecycle, targetability, distance, DoT expiry ----
        new(EnemyIdentity, GroupTarget, BardProjectionProvenance.Derived, BardProjectionUse.Legality),
        new(EnemyTargetable, GroupTarget, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(EnemyHp, GroupTarget, BardProjectionProvenance.Observed, BardProjectionUse.Valuation),
        new(EnemyDistance, GroupTarget, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(EnemyHitbox, GroupTarget, BardProjectionProvenance.Absent, BardProjectionUse.Valuation),
        new(EnemyDots, GroupTarget, BardProjectionProvenance.Observed, BardProjectionUse.Valuation),

        // ---- (4) party buffs, player controls, obligations, timeline ----
        // 队友 buff 相位：观测层算得出（`BardState.PartyBuffActive`），但 `PlannerState` 里
        // **没有对应字段**，所以它进不了推演。标 `Absent` 说的是"这个维度结构上到不了规划器"。
        new(PartyBuffs, GroupEnvironment, BardProjectionProvenance.Absent, BardProjectionUse.Valuation),
        // 玩家控制：经内核构造参数传进来（`BardPlanningKernel(constraints:)`），不逐帧投影。
        // 规划器看得见它，所以说 `Derived` 是对的；它不是帧的字段。
        new(Constraints, GroupEnvironment, BardProjectionProvenance.Derived, BardProjectionUse.Legality),
        new(Obligations, GroupEnvironment, BardProjectionProvenance.Absent, BardProjectionUse.Valuation),
        // 时间轴事件：`PlannerState.TimelineEvents` 有消费者（`BardEventSchedule` 会把它们变成
        // 推进边界），但**今天没有投影写入点**——桥从不填它。所以"时间轴影响决策"这句话
        // 在生产路径上仍然不成立，标 `Absent` 才是实话。
        new(TimelineEvents, GroupEnvironment, BardProjectionProvenance.Absent, BardProjectionUse.Legality),
        new(Phase, GroupEnvironment, BardProjectionProvenance.Absent, BardProjectionUse.Valuation),

        // ---- (5) source loss, event gaps, history cutoff, epoch and publication generation ----
        new(Versions, GroupProvenance, BardProjectionProvenance.Derived, BardProjectionUse.Legality),
        new(SessionEpoch, GroupProvenance, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(HistoryCutoffMs, GroupProvenance, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
    ];
    /// <summary>全部行（顺序即清单顺序）。</summary>
    public static ReadOnlySpan<BardProjectionField> Rows => Table;

    /// <summary>按字段名查一行；找不到返回 <c>null</c>。</summary>
    public static BardProjectionField? Find(string name)
    {
        foreach (var row in Table)
        {
            if (string.Equals(row.Name, name, StringComparison.Ordinal))
                return row;
        }

        return null;
    }

    /// <summary>某一档的字段数（门禁用它核对"分档表不是空的"）。</summary>
    public static int CountOf(BardProjectionUse use)
    {
        var count = 0;
        foreach (var row in Table)
        {
            if (row.Use == use)
                count++;
        }

        return count;
    }

    /// <summary>某一组里有几行（门禁用它核对五组都不是空的）。</summary>
    public static int CountInGroup(int group)
    {
        var count = 0;
        foreach (var row in Table)
        {
            if (row.Group == group)
                count++;
        }

        return count;
    }

    /// <summary>
    /// **今天结构上量不到的字段名**（按表顺序）。这条读数是"缺能力"与"这一帧没读到"的分界：
    /// 前者要靠补帧契约或补写入点才能消失，后者下一帧可能就好了。
    /// </summary>
    public static IReadOnlyList<string> AbsentFields()
    {
        var result = new List<string>();
        foreach (var row in Table)
        {
            if (row.Provenance == BardProjectionProvenance.Absent)
                result.Add(row.Name);
        }

        return result;
    }
}
