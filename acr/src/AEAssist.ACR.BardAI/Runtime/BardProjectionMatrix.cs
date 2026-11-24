namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>一个未知项按用途分档：缺了它挡不挡动作。</summary>
public enum BardProjectionUse : byte
{
    /// <summary>决定合法性/安全：缺了它不许提交相关动作。</summary>
    Legality = 0,

    /// <summary>只影响估值：缺了它照转，按保守值估并如实报告。</summary>
    Valuation = 1,
}

/// <summary>字段的已知性来源：填得进去是因为读到了什么。</summary>
public enum BardProjectionProvenance : byte
{
    /// <summary>直接来自当帧契约字段；读不到就留未知，不猜。</summary>
    Observed = 0,

    /// <summary>由观测量派生（例如下一层充能到期 = 当前时刻 + 剩余量）。</summary>
    Derived = 1,

    /// <summary>没有生产者：结构上量不到，不是这一帧恰好没读到。</summary>
    Absent = 2,
}

/// <summary>投影字段矩阵的一行：字段名 + 所属组 + 已知性来源 + 用途分档。</summary>
public readonly record struct BardProjectionField(
    // 字段名，与 `PlannerState` / `BardState` 上的成员同名。
    string Name,
    // 所属组，下标进 <see cref="BardProjectionMatrix.Groups"/>。
    int Group,
    BardProjectionProvenance Provenance,
    BardProjectionUse Use);

/// <summary>
/// 最低清单的五组字段，逐项一行；顺序即清单顺序，门禁测试按组数数，调顺序要同时改测试。
/// 五列的散文描述在 `docs/contracts/brd-projection-v1.md`，两边靠字段名逐字对齐。
/// 填不进去的字段一律标 <see cref="BardProjectionProvenance.Absent"/>，不留「看起来合理的默认值」。
/// </summary>
public static class BardProjectionMatrix
{
    public const string GcdRemainingMs = "GcdRemainingMs";
    public const string GcdDurationMs = "GcdDurationMs";
    public const string AnimationLockRemainingMs = "AnimationLockRemainingMs";
    public const string RecastGroupCharges = "RecastGroups[].Charges";
    public const string RecastGroupNextChargeAtMs = "RecastGroups[].NextChargeAtMs";
    public const string InFlight = "InFlight[]";
    public const string Cast = "CastActionId/CastRemainingMs";
    public const string SelfStatuses = "SelfStatuses[]";
    public const string ActiveSong = "ActiveSong";
    public const string SongRemainingMs = "SongRemainingMs";
    public const string Resources = "Repertoire/SoulVoice";
    public const string Coda = "CodaMage/CodaArmy/CodaWanderer";
    public const string MuseEthos = "MuseStacks/MuseRemainingMs/EthosStacks/EthosRemainingMs";
    public const string GlobalProcTicks = "GlobalProcTicks";
    public const string EnemyIdentity = "Enemies[].Identity";
    public const string EnemyTargetable = "Enemies[].IsTargetable";
    public const string EnemyHp = "Enemies[].Hp/MaxHp/HasKnownHp";
    public const string EnemyDistance = "Enemies[].DistanceMilliYalms";
    public const string EnemyHitbox = "Enemies[].HitboxRadiusMilliYalms";
    public const string EnemyDots = "Enemies[].DotSlots";
    public const string PartyBuffs = "PartyBuffActive/NextPartyBuffMs";
    public const string Constraints = "Constraints";
    public const string Obligations = "Obligations[]";
    public const string TimelineEvents = "TimelineEvents[]";
    public const string Phase = "Phase";
    public const string Versions = "Versions";
    public const string SessionEpoch = "RuntimeSessionId/SamplerGeneration";
    public const string HistoryCutoffMs = "HistoryCutoffMs";

    /// <summary>五组组名，下标与 <see cref="BardProjectionField.Group"/> 对应。</summary>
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
        // (1) GCD 基础、复唱组、动画锁、队列与在途
        new(GcdRemainingMs, GroupGcd, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        // 帧报了就用帧的单槽时长，没报保留模型常数（技能速度的保守近似）。
        new(GcdDurationMs, GroupGcd, BardProjectionProvenance.Derived, BardProjectionUse.Valuation),
        new(AnimationLockRemainingMs, GroupGcd, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(RecastGroupCharges, GroupGcd, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(RecastGroupNextChargeAtMs, GroupGcd, BardProjectionProvenance.Derived, BardProjectionUse.Legality),
        new(InFlight, GroupGcd, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(Cast, GroupGcd, BardProjectionProvenance.Observed, BardProjectionUse.Legality),

        // (2) 自身状态、歌、资源与触发
        new(SelfStatuses, GroupSelf, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(ActiveSong, GroupSelf, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(SongRemainingMs, GroupSelf, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(Resources, GroupSelf, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(Coda, GroupSelf, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(MuseEthos, GroupSelf, BardProjectionProvenance.Absent, BardProjectionUse.Valuation),
        new(GlobalProcTicks, GroupSelf, BardProjectionProvenance.Absent, BardProjectionUse.Valuation),

        // (3) 目标身份、生命周期、可选状态、距离、DoT 到期
        new(EnemyIdentity, GroupTarget, BardProjectionProvenance.Derived, BardProjectionUse.Legality),
        new(EnemyTargetable, GroupTarget, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(EnemyHp, GroupTarget, BardProjectionProvenance.Observed, BardProjectionUse.Valuation),
        new(EnemyDistance, GroupTarget, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(EnemyHitbox, GroupTarget, BardProjectionProvenance.Absent, BardProjectionUse.Valuation),
        new(EnemyDots, GroupTarget, BardProjectionProvenance.Observed, BardProjectionUse.Valuation),

        // (4) 团辅、玩家控制、机制义务、时间轴
        // 队友 buff 相位：观测层算得出，但 `PlannerState` 没有对应字段，进不了推演。
        new(PartyBuffs, GroupEnvironment, BardProjectionProvenance.Absent, BardProjectionUse.Valuation),
        // 玩家控制经内核构造参数传入，不逐帧投影。
        new(Constraints, GroupEnvironment, BardProjectionProvenance.Derived, BardProjectionUse.Legality),
        new(Obligations, GroupEnvironment, BardProjectionProvenance.Absent, BardProjectionUse.Valuation),
        // 时间轴事件：有消费者（`BardEventSchedule` 变成推进边界），但没有投影写入点。
        new(TimelineEvents, GroupEnvironment, BardProjectionProvenance.Absent, BardProjectionUse.Legality),
        new(Phase, GroupEnvironment, BardProjectionProvenance.Absent, BardProjectionUse.Valuation),

        // (5) 来源衰减、事件缺口、历史截断、纪元与发布代次
        new(Versions, GroupProvenance, BardProjectionProvenance.Derived, BardProjectionUse.Legality),
        new(SessionEpoch, GroupProvenance, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
        new(HistoryCutoffMs, GroupProvenance, BardProjectionProvenance.Observed, BardProjectionUse.Legality),
    ];

    /// <summary>全部行，顺序即清单顺序。</summary>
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
}
