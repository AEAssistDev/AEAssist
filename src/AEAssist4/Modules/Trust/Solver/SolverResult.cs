using System.Numerics;

namespace AEAssist4.Trust;

/// <summary>
/// 混合几何求解器最终命中的求解层级。
/// </summary>
public enum SolveTier : byte
{
    /// <summary>未执行或无效求解。</summary>
    None = 0,

    /// <summary>L0 原地安全驻留（通过 Horizon-Safe 闸门且满足目标）。</summary>
    L0Stay = 1,

    /// <summary>L0 解析直解（一步到达连续精确安全点）。</summary>
    L0Analytic = 2,

    /// <summary>L1 粗栅格 SIPP 时空走廊（未能进一步精修或兜底回落）。</summary>
    L1CoarseSipp = 3,

    /// <summary>L2 局部解析精修与切线拉直（在 L1 走廊基础上精确到 0.01y 并完成拉直）。</summary>
    L2AnalyticRefined = 4,

    /// <summary>无可行步行逃生解（例如全屏不可避或起手即超时，供上层转走减伤/防击退）。</summary>
    Unavoidable = 5
}

/// <summary>
/// 混合求解器静态配置参数（值类型，零堆分配）。
/// </summary>
public readonly struct SolverConfig
{
    /// <summary>默认配置（遵循 FFXIV 0y 质点判定 + 0.25y 安全裕度与 #11 审校参数）。</summary>
    public static SolverConfig Default => new()
    {
        SafetyMarginYalms = 0.25f,
        SoftMarginYalms = 0.75f,
        DefaultPlayerSpeedYalmsPerSec = 6.0f,
        SprintSpeedYalmsPerSec = 7.8f,
        SnapshotCushionSec = 0.45f,
        L0HorizonSafeSec = 6.0f,
        L0MinDwellSec = 1.5f,
        TerminalDwellSec = 1.5f,
        CoarseResolutionYalms = 1.5f,
        TimeStepSec = 0.25f,
        ArrivalDeadbandYalms = 0.25f,
        MaxNarrowGapRetries = 2,
        MaxSippExpandedNodes = 2048
    };

    /// <summary>硬安全裕度 ε（默认 0.25y）。</summary>
    public float SafetyMarginYalms { get; init; }

    /// <summary>贴边软安全裕度（用于代价函数柔和推离危险边）。</summary>
    public float SoftMarginYalms { get; init; }

    /// <summary>默认玩家常规移动速度（FFXIV 战斗常速 6.0 yalms/s）。</summary>
    public float DefaultPlayerSpeedYalmsPerSec { get; init; }

    /// <summary>疾跑速度（FFXIV 疾跑 7.8 yalms/s）。</summary>
    public float SprintSpeedYalmsPerSec { get; init; }

    /// <summary>网络与服务器快照缓冲时长 τ_snapshot（默认 0.45s）。</summary>
    public float SnapshotCushionSec { get; init; }

    /// <summary>L0 原地驻留必须满足的未来安全视野（默认 6.0s）。</summary>
    public float L0HorizonSafeSec { get; init; }

    /// <summary>L0 直解落点到达后须满足的最小安全驻留时长（默认 1.5s）。</summary>
    public float L0MinDwellSec { get; init; }

    /// <summary>L1/L2 终点须满足的最小安全驻留时长（默认 1.5s）。</summary>
    public float TerminalDwellSec { get; init; }

    /// <summary>L1 粗栅格基础步长（1.5y ~ 2.0y）。</summary>
    public float CoarseResolutionYalms { get; init; }

    /// <summary>64-bit 时空位图单 bit 时间步长（0.25s × 64 = 16s）。</summary>
    public float TimeStepSec { get; init; }

    /// <summary>到达死区半径（距离小于该值视为无需位移，防抽搐）。</summary>
    public float ArrivalDeadbandYalms { get; init; }

    /// <summary>L2 证实窄缝不可通后的最大局部重搜次数（默认 2 次）。</summary>
    public int MaxNarrowGapRetries { get; init; }

    /// <summary>单次 SIPP 搜索最大展开节点上限（单线程性能护栏）。</summary>
    public int MaxSippExpandedNodes { get; init; }
}

/// <summary>
/// 求解器输入的玩家瞬时状态（值类型，零分配）。
/// </summary>
public readonly struct SolverPlayerState
{
    /// <summary>玩家当前世界坐标（X, Z）。</summary>
    public Vector2 Position { get; init; }

    /// <summary>当前有效移速（≤0 时回落配置默认 6.0y/s）。</summary>
    public float MoveSpeedYalmsPerSec { get; init; }

    /// <summary>当前是否处于读条状态。</summary>
    public bool IsCasting { get; init; }

    /// <summary>剩余读条秒数。</summary>
    public float RemainingCastSec { get; init; }

    /// <summary>当前是否处于可滑步窗口（最后 ~0.5s）。</summary>
    public bool SlidecastWindowActive { get; init; }

    /// <summary>是否已真实观测到防击退免疫 Buff 上身（仅上身后才豁免击退位移）。</summary>
    public bool HasObservedAntiKnockbackImmunity { get; init; }

    /// <summary>防击退免疫 Buff 剩余秒数。</summary>
    public float AntiKnockbackImmunityRemainingSec { get; init; }

    /// <summary>快速构造常规静止玩家状态。</summary>
    public static SolverPlayerState Standing(Vector2 position, float moveSpeedYalmsPerSec = 6.0f) =>
        new() { Position = position, MoveSpeedYalmsPerSec = moveSpeedYalmsPerSec };
}

/// <summary>
/// 混合几何求解器单帧输出（纯值类型，零 GC；完整航点列表存于对应 <see cref="SolverWorkspace.RefinedWaypoints"/>）。
/// </summary>
public readonly struct SolverResult
{
    /// <summary>是否需要执行移动。</summary>
    public bool NeedsMove { get; init; }

    /// <summary>最终目标安全点（连续精确坐标）。</summary>
    public Vector2 TargetPoint { get; init; }

    /// <summary>当前第一步航点（无须移动时等于当前位置）。</summary>
    public Vector2 NextWaypoint { get; init; }

    /// <summary>精修折线航点总数（位于 <see cref="SolverWorkspace.RefinedWaypoints"/>）。</summary>
    public int WaypointCount { get; init; }

    /// <summary>路径中是否包含 SIPP 原地等待（如 Exaflare 踩尾穿行）。</summary>
    public bool HasSippWait { get; init; }

    /// <summary>SIPP 等待点世界坐标。</summary>
    public Vector2 WaitPoint { get; init; }

    /// <summary>在等待点需要停留的秒数。</summary>
    public float WaitDurationSec { get; init; }

    /// <summary>距必须开始移动的剩余宽裕秒数（安全无威胁时为 <see cref="float.PositiveInfinity"/>）。</summary>
    public float TimeUntilMandatoryMoveSec { get; init; }

    /// <summary>推荐滑步移动方向（单位向量；无须滑步时为 <see cref="Vector2.Zero"/>）。</summary>
    public Vector2 PreferredSlidecastDir { get; init; }

    /// <summary>是否必须立即打断当前读条以保命。</summary>
    public bool MustInterruptCast { get; init; }

    /// <summary>是否建议宿主开启防击退技能。</summary>
    public bool WantAntiKnockback { get; init; }

    /// <summary>是否建议宿主开启疾跑（常规移速不足或逃生紧迫）。</summary>
    public bool WantSprint { get; init; }

    /// <summary>本次求解最终命中层级。</summary>
    public SolveTier Tier { get; init; }

    /// <summary>目标点处的最小危险原语 SDF（正值越大越安全）。</summary>
    public float TargetMinHazardSdf { get; init; }

    /// <summary>L0/L2 评估的解析候选点数（诊断统计）。</summary>
    public int EvaluatedCandidates { get; init; }

    /// <summary>L1 SIPP 展开节点数（诊断统计）。</summary>
    public int ExpandedSippNodes { get; init; }

    /// <summary>L2 窄缝验证失败触发的重搜次数（诊断统计）。</summary>
    public int NarrowGapRetries { get; init; }

    /// <summary>单帧求解耗时（微秒；传入 <c>IComputeClock</c> 时填充，否则为 0）。</summary>
    public long ElapsedMicroseconds { get; init; }
}
