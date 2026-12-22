using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust;

/// <summary>
/// 后台战术求解任务的触发优先级分级。
/// </summary>
public enum ComputeTriggerPriority : byte
{
    /// <summary>P0 关键突发事件（新机制/点名/分身/Debuff/队友阵亡/偏差超限），立即抢占取消旧求解并重算。</summary>
    P0Critical = 0,

    /// <summary>P1 协同重排事件（队友意图或位置变化超过滞回阈值），合并入下一轮求解。</summary>
    P1Cooperative = 1,

    /// <summary>P2 稳态周期保鲜（10~20Hz），不打断正在进行中的高精求解。</summary>
    P2Periodic = 2
}

/// <summary>
/// 时间参数化轨迹段的执行移动模式。
/// </summary>
public enum TrajectoryMoveMode : byte
{
    /// <summary>常规跑动位移。</summary>
    Run = 0,

    /// <summary>原地等待区间（如 SIPP 踩尾等待前波结算）。</summary>
    Wait = 1,

    /// <summary>到达后急停驻留。</summary>
    Stop = 2,

    /// <summary>滑步微调位移。</summary>
    Slidecast = 3,

    /// <summary>强制移动朝向锁定段。</summary>
    ForcedMarch = 4
}

/// <summary>
/// 疾跑调度指令优先级分级。
/// </summary>
public enum SprintDirectivePriority : byte
{
    /// <summary>无需疾跑。</summary>
    None = 0,

    /// <summary>贪 GCD / 身位优化类软疾跑（受 60s 时间轴预留封锁）。</summary>
    UptimeOptimization = 1,

    /// <summary>多分支最坏兜底类安全疾跑（受 60s 时间轴预留约束）。</summary>
    ContingencySafety = 2,

    /// <summary>物理必死可达性或剧本硬声明疾跑（可破除预留自救）。</summary>
    MandatoryHard = 3
}

/// <summary>
/// 特殊机制即时护栏标记位（供同步实时护栏与 WorldHints 零分配传递）。
/// </summary>
[Flags]
public enum TacticalSpecialModeFlags : ushort
{
    /// <summary>无特殊模式。</summary>
    None = 0,

    /// <summary>热病禁行动与平 A。</summary>
    Pyretic = 1 << 0,

    /// <summary>静止 / 加速度炸弹禁移动与动作。</summary>
    Stillness = 1 << 1,

    /// <summary>冻结禁动护栏。</summary>
    DeepFreeze = 1 << 2,

    /// <summary>存在生效中的凝视禁止弧。</summary>
    GazeForbiddenArcActive = 1 << 3,

    /// <summary>强制移动朝向锁激活。</summary>
    ForcedMarchFacingLock = 1 << 4,

    /// <summary>回返定身前朝向锁激活。</summary>
    ReturnPreFacingLock = 1 << 5,

    /// <summary>要求抑制普通战斗技能。</summary>
    SuppressActions = 1 << 6,

    /// <summary>要求暂停新读条。</summary>
    HoldCasts = 1 << 7,

    /// <summary>要求抑制会自动面向目标的技能。</summary>
    SuppressTargetFacingActions = 1 << 8,

    /// <summary>要求停止自动攻击（平 A）。</summary>
    StopAutoAttack = 1 << 9
}

/// <summary>
/// 单个时间参数化轨迹段（值类型，零堆分配）。
/// </summary>
public readonly struct TrajectorySegment
{
    /// <summary>段起点世界坐标（X, Z）。</summary>
    public Vector2 StartXZ { get; init; }

    /// <summary>段终点世界坐标（X, Z）。</summary>
    public Vector2 EndXZ { get; init; }

    /// <summary>预计到达 <see cref="EndXZ"/> 的逻辑时刻（秒）。</summary>
    public float ArriveAtSec { get; init; }

    /// <summary>离开 <see cref="EndXZ"/> 进入下一段的逻辑时刻（秒；大于 <see cref="ArriveAtSec"/> 表示原地等待区间）。</summary>
    public float DepartAtSec { get; init; }

    /// <summary>本段移动模式。</summary>
    public TrajectoryMoveMode MoveMode { get; init; }

    /// <summary>本段是否要求锁定角色朝向。</summary>
    public bool HasFacingLock { get; init; }

    /// <summary>锁定的目标朝向（弧度，游戏约定 <c>(sin f, cos f)</c>）。</summary>
    public float LockedFacingRad { get; init; }

    /// <summary>所属多阶段运动会编号（0 基）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>本段是否依赖疾跑速度满足时限。</summary>
    public bool RequiresSprint { get; init; }
}

/// <summary>
/// 疾跑规划与 60s CD 预留指令（纯值类型）。
/// </summary>
public readonly struct SprintPlanDirective
{
    /// <summary>当前轨迹是否需要触发疾跑。</summary>
    public bool IsRequired { get; init; }

    /// <summary>疾跑需求优先级。</summary>
    public SprintDirectivePriority Priority { get; init; }

    /// <summary>最早允许触发疾跑的逻辑时刻（秒）。</summary>
    public float EarliestTriggerSec { get; init; }

    /// <summary>最后不归点时刻 PONR（秒；越过此点再开疾跑将物理不可达）。</summary>
    public float PonrSec { get; init; }

    /// <summary>推荐开启疾跑的世界坐标触发点（X, Z）。</summary>
    public Vector2 TriggerPointXZ { get; init; }

    /// <summary>疾跑 CD 当前是否被未来 60s+ 时间轴硬机制预留封锁。</summary>
    public bool IsReservedByTimeline { get; init; }

    /// <summary>疾跑不可用或预留时是否已启用降级步行方案。</summary>
    public bool DegradePlanActive { get; init; }
}

/// <summary>
/// 队友瞬时位姿与速度快照（用于跨线程不可变拷贝，零堆分配）。
/// </summary>
public readonly struct TacticalAllyPose
{
    /// <summary>队友实体唯一标识。</summary>
    public ulong EntityId { get; init; }

    /// <summary>当前世界坐标（X, Z）。</summary>
    public Vector2 PositionXZ { get; init; }

    /// <summary>当前平滑速度向量（yalms/s）。</summary>
    public Vector2 VelocityXZ { get; init; }

    /// <summary>当前朝向弧度。</summary>
    public float FacingRad { get; init; }

    /// <summary>8 人高难职能站位标记。</summary>
    public PartyPosition PartyPosition { get; init; }

    /// <summary>职能类别。</summary>
    public JobRole Role { get; init; }

    /// <summary>是否存活。</summary>
    public bool IsAlive { get; init; }

    /// <summary>是否失能（眩晕/冰冻/倒地等无法自主位移）。</summary>
    public bool IsIncapacitated { get; init; }

    /// <summary>是否正在读条。</summary>
    public bool IsCasting { get; init; }

    /// <summary>是否为亲信/剧情辅助 NPC。</summary>
    public bool IsNpcBuddy { get; init; }
}

/// <summary>
/// 多阶段运动会的单阶段目标锚点快照（用于轨迹诊断与雷达标号）。
/// </summary>
public readonly struct TacticalStageAnchor
{
    /// <summary>阶段序号（0 基）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>阶段目标坐标（X, Z）。</summary>
    public Vector2 PositionXZ { get; init; }

    /// <summary>预计到达时刻（秒）。</summary>
    public float ArriveAtSec { get; init; }

    /// <summary>在锚点驻留等待时长（秒）。</summary>
    public float DwellSec { get; init; }

    /// <summary>阶段附加动作标记位。</summary>
    public byte ActionFlags { get; init; }

    /// <summary>该阶段是否存在朝向锁定要求。</summary>
    public bool HasFacingLock { get; init; }

    /// <summary>阶段锁定朝向弧度。</summary>
    public float LockedFacingRad { get; init; }
}

/// <summary>
/// 8 人组合站位分配结果单条快照（值类型）。
/// </summary>
public readonly struct TacticalSlotAssignment
{
    /// <summary>成员实体 ID。</summary>
    public ulong EntityId { get; init; }

    /// <summary>分配到的职能槽位。</summary>
    public PartyPosition AssignedSlot { get; init; }

    /// <summary>分配槽位对应的世界坐标（X, Z）。</summary>
    public Vector2 AssignedAnchorXZ { get; init; }

    /// <summary>所属阶段序号。</summary>
    public byte StageIndex { get; init; }

    /// <summary>槽位是否已进入承诺锁死期。</summary>
    public bool IsLocked { get; init; }
}

/// <summary>
/// 凝视类禁止朝向弧段规约（当角色朝向落于 <c>[CenterAngleRad - HalfAngleRad, CenterAngleRad + HalfAngleRad]</c> 时违规）。
/// </summary>
public readonly struct ForbiddenFacingArc
{
    /// <summary>禁止弧中心角（弧度，游戏约定 <c>(sin f, cos f)</c>；通常为指向凝视源的方位角）。</summary>
    public float CenterAngleRad { get; init; }

    /// <summary>禁止弧半角宽度（弧度，范围 <c>(0, π]</c>）。</summary>
    public float HalfAngleRad { get; init; }

    /// <summary>机制结算生效时刻（秒）。</summary>
    public float ActivateAtSec { get; init; }

    /// <summary>禁止约束失效时刻（秒）。</summary>
    public float ExpireAtSec { get; init; }

    /// <summary>是否属于 <c>Return</c> 定身前锁向场景（启用额外 50ms 定身包抖动提前量）。</summary>
    public bool IsReturnStun { get; init; }

    /// <summary>由玩家坐标与凝视源坐标构造指向凝视源的禁止弧。</summary>
    public static ForbiddenFacingArc FromGazeSource(
        Vector2 selfPosXZ,
        Vector2 sourcePosXZ,
        float halfAngleRad,
        float activateAtSec,
        float expireAtSec,
        bool isReturnStun = false)
    {
        var delta = sourcePosXZ - selfPosXZ;
        var center = delta.LengthSquared() > 1e-8f ? MathF.Atan2(delta.X, delta.Y) : 0f;
        return new ForbiddenFacingArc
        {
            CenterAngleRad = center,
            HalfAngleRad = Math.Clamp(halfAngleRad, 0f, MathF.PI),
            ActivateAtSec = activateAtSec,
            ExpireAtSec = expireAtSec,
            IsReturnStun = isReturnStun
        };
    }
}

/// <summary>
/// 热病 / 静止 / 冻结急停时间窗规约（纯值类型）。
/// </summary>
public readonly struct StillnessWindowSpec
{
    /// <summary>是否存在活跃或即将生效的静止 / 热病窗。</summary>
    public bool IsActive { get; init; }

    /// <summary>对应的外部世界特殊机制类型。</summary>
    public WorldSpecialMode Mode { get; init; }

    /// <summary>机制快照/生效起始时刻（秒）。</summary>
    public float StartSec { get; init; }

    /// <summary>机制预计结束时刻（秒）。</summary>
    public float ScheduledEndSec { get; init; }

    /// <summary>是否已真实观测到状态移除或结算完成（满足解禁红线）。</summary>
    public bool StatusRemovedOrResolved { get; init; }
}

/// <summary>
/// 传递给后台求解器的场地与走廊可行走摘要（纯值类型，不持有可变主线程对象引用）。
/// </summary>
public readonly struct TacticalArenaSummary
{
    /// <summary>Boss 场地边界不可变值描述。</summary>
    public ArenaBounds Arena { get; init; }

    /// <summary>是否存在活跃迷宫走廊局部可行走补丁。</summary>
    public bool HasCorridorPatch { get; init; }

    /// <summary>走廊补丁中心世界坐标（X, Z）。</summary>
    public Vector2 CorridorCenterXZ { get; init; }

    /// <summary>走廊补丁半边长（yalms）。</summary>
    public float CorridorHalfExtentYalms { get; init; }

    /// <summary>走廊已知可行走格数量摘要。</summary>
    public ushort WalkableCellCount { get; init; }
}

/// <summary>
/// <see cref="CommittedTrajectoryPlan.EvaluateAt"/> 的单时刻 O(1) 插值采样结果（纯值类型）。
/// </summary>
public readonly struct TrajectorySample
{
    /// <summary>采样是否有效。</summary>
    public bool IsValid { get; init; }

    /// <summary>当前时刻的期望世界坐标（X, Z）。</summary>
    public Vector2 PositionXZ { get; init; }

    /// <summary>当前时刻的期望速度向量（yalms/s）。</summary>
    public Vector2 VelocityXZ { get; init; }

    /// <summary>当前所处轨迹段的移动模式。</summary>
    public TrajectoryMoveMode MoveMode { get; init; }

    /// <summary>当前是否处于原地等待区间（<c>[ArriveAtSec, DepartAtSec]</c> 或 <see cref="TrajectoryMoveMode.Wait"/>）。</summary>
    public bool IsWaiting { get; init; }

    /// <summary>当前是否存在朝向锁定要求。</summary>
    public bool HasFacingLock { get; init; }

    /// <summary>锁定朝向弧度。</summary>
    public float LockedFacingRad { get; init; }

    /// <summary>所属阶段编号。</summary>
    public byte StageIndex { get; init; }

    /// <summary>当前段是否需要疾跑。</summary>
    public bool RequiresSprint { get; init; }

    /// <summary>命中的轨迹段索引。</summary>
    public int SegmentIndex { get; init; }

    /// <summary>轨迹是否已抵达最终终点并完成全部段。</summary>
    public bool IsCompleted { get; init; }
}

/// <summary>
/// 预分配固定容量的后台战术求解输入槽（跨线程三缓冲传递，稳态 0 B GC）。
/// 仅包含拷贝自 <c>CombatFrame</c> 与动作系统的纯值事实，严禁持有 Dalamud/MemApi/ImGui 对象引用。
/// </summary>
public sealed class TacticalInputSlot
{
    /// <summary>预分配最大队友槽位数（标准 8 人小队）。</summary>
    public const int MaxAllies = 8;

    /// <summary>预分配最大活跃危险原语数（对齐 64-bit 位图）。</summary>
    public const int MaxHazards = 64;

    /// <summary>预分配最大同时凝视禁止弧数。</summary>
    public const int MaxForbiddenArcs = 8;

    /// <summary>当前战斗/阶段纪元号（跨阶段或重置时递增，用于立即丢弃跨纪元旧解）。</summary>
    public ulong Epoch;

    /// <summary>本次提交的单调代际号。</summary>
    public long Generation;

    /// <summary>关联的协同取消代际号（P0 关键事件或 Epoch 失效时推进）。</summary>
    public long CancelGeneration;

    /// <summary>输入快照在主线程采样的单调时间戳（毫秒）。</summary>
    public long InputSampledAtMs;

    /// <summary>当前逻辑时间（秒）。</summary>
    public float NowSec;

    /// <summary>本次触发的求解优先级。</summary>
    public ComputeTriggerPriority TriggerPriority;

    /// <summary>前向预测起算时刻 <c>t_commit = t_0 + T_hat_solve</c>（秒）。</summary>
    public float SolveOriginTimeSec;

    /// <summary>前向预测后的自身起算坐标（X, Z）。</summary>
    public Vector2 ExtrapolatedSelfXZ;

    /// <summary>调用方是否已显式填写前向预测起算时刻与坐标（为 false 时由宿主自动按速度和估算耗时外推）。</summary>
    public bool HasExplicitSolveOrigin;

    /// <summary>用于前向预测的估算求解耗时（秒）。</summary>
    public float EstimatedSolveLatencySec;

    /// <summary>玩家采样瞬时坐标（X, Z）。</summary>
    public Vector2 SelfPositionXZ;

    /// <summary>玩家采样瞬时速度（yalms/s）。</summary>
    public Vector2 SelfVelocityXZ;

    /// <summary>玩家采样瞬时朝向（弧度）。</summary>
    public float SelfFacingRad;

    /// <summary>玩家有效移速（yalms/s）。</summary>
    public float MoveSpeedYalmsPerSec;

    /// <summary>玩家当前是否正在读条。</summary>
    public bool IsCasting;

    /// <summary>剩余读条时长（秒）。</summary>
    public float RemainingCastSec;

    /// <summary>当前是否处于滑步窗口。</summary>
    public bool SlidecastWindowActive;

    /// <summary>疾跑技能剩余冷却（秒；0 表示就绪）。</summary>
    public float SprintCooldownRemainingSec;

    /// <summary>疾跑 Buff（StatusId=50）剩余时长（秒）。</summary>
    public float SprintBuffRemainingSec;

    /// <summary>当前动作动画锁剩余时长（秒）。</summary>
    public float AnimationLockRemainingSec;

    /// <summary>当前 GCD 剩余时长（秒）。</summary>
    public float GcdRemainingSec;

    /// <summary>是否已真实观测到防击退免疫 Buff 上身。</summary>
    public bool HasObservedAntiKnockbackImmunity;

    /// <summary>防击退免疫 Buff 剩余时长（秒）。</summary>
    public float AntiKnockbackImmunityRemainingSec;

    /// <summary>疾跑是否被未来 60s+ 时间轴硬机制预留。</summary>
    public bool SprintReservedByTimeline;

    /// <summary>玩家在 8 人队中的站位标记。</summary>
    public PartyPosition SelfPartyPosition;

    /// <summary>当前求解目标规约。</summary>
    public GoalSpec Goal;

    /// <summary>当前生效的 150ms 延迟预算模型。</summary>
    public LatencyBudgetModel LatencyBudget;

    /// <summary>求解器参数配置。</summary>
    public SolverConfig SolverConfig;

    /// <summary>场地与走廊可行走摘要。</summary>
    public TacticalArenaSummary ArenaSummary;

    /// <summary>当前静止 / 热病 / 冻结时间窗规约。</summary>
    public StillnessWindowSpec StillnessWindow;

    /// <summary>预分配 8 队友位姿与速度数组。</summary>
    public readonly TacticalAllyPose[] Allies = new TacticalAllyPose[MaxAllies];

    /// <summary>有效队友数量（<c>0..MaxAllies</c>）。</summary>
    public int AllyCount;

    /// <summary>预分配 64 活跃危险原语数组。</summary>
    public readonly HazardPrimitive[] Hazards = new HazardPrimitive[MaxHazards];

    /// <summary>有效危险原语数量（<c>0..MaxHazards</c>）。</summary>
    public int HazardCount;

    /// <summary>预分配凝视禁止弧数组。</summary>
    public readonly ForbiddenFacingArc[] ForbiddenArcs = new ForbiddenFacingArc[MaxForbiddenArcs];

    /// <summary>有效凝视禁止弧数量（<c>0..MaxForbiddenArcs</c>）。</summary>
    public int ForbiddenArcCount;

    /// <summary>预分配 Layer 2 8 人组合槽位分配快照数组（供后台内核透传至 <see cref="CommittedTrajectoryPlan"/>）。</summary>
    public readonly TacticalSlotAssignment[] SlotAssignments = new TacticalSlotAssignment[MaxAllies];

    /// <summary>有效 8 人槽位分配数量（<c>0..MaxAllies</c>）。</summary>
    public int SlotAssignmentCount;

    /// <summary>本次提交是否携带 Layer 1/2 桥接完成的多阶段联合规划问题（为 false 时自动退回单阶段精确求解）。</summary>
    public bool HasMultiStageChoreography;

    /// <summary>预分配的多阶段联合规划问题槽（由 <see cref="ChoreographyToPlannerAdapter"/> 原地填充，0 B 堆分配）。</summary>
    public readonly MultiStagePlanProblem ChoreographyProblem = new();

    /// <summary>清空本槽字段与有效计数（不释放预分配数组，0 B 分配）。</summary>
    public void Clear()
    {
        Epoch = 0;
        Generation = 0;
        CancelGeneration = 0;
        InputSampledAtMs = 0;
        NowSec = 0f;
        TriggerPriority = ComputeTriggerPriority.P2Periodic;
        SolveOriginTimeSec = 0f;
        ExtrapolatedSelfXZ = Vector2.Zero;
        HasExplicitSolveOrigin = false;
        EstimatedSolveLatencySec = 0f;
        SelfPositionXZ = Vector2.Zero;
        SelfVelocityXZ = Vector2.Zero;
        SelfFacingRad = 0f;
        MoveSpeedYalmsPerSec = 6.0f;
        IsCasting = false;
        RemainingCastSec = 0f;
        SlidecastWindowActive = false;
        SprintCooldownRemainingSec = 0f;
        SprintBuffRemainingSec = 0f;
        AnimationLockRemainingSec = 0f;
        GcdRemainingSec = 0f;
        HasObservedAntiKnockbackImmunity = false;
        AntiKnockbackImmunityRemainingSec = 0f;
        SprintReservedByTimeline = false;
        SelfPartyPosition = PartyPosition.None;
        Goal = GoalSpec.None();
        LatencyBudget = LatencyBudgetModel.Default;
        SolverConfig = SolverConfig.Default;
        ArenaSummary = new TacticalArenaSummary { Arena = ArenaBounds.CreateUnbounded() };
        StillnessWindow = default;
        AllyCount = 0;
        HazardCount = 0;
        ForbiddenArcCount = 0;
        SlotAssignmentCount = 0;
        HasMultiStageChoreography = false;
        ChoreographyProblem.StageCount = 0;
    }

    /// <summary>从另一输入槽原地深拷贝全部值事实（0 B 堆分配）。</summary>
    public void CopyFrom(TacticalInputSlot source)
    {
        Epoch = source.Epoch;
        Generation = source.Generation;
        CancelGeneration = source.CancelGeneration;
        InputSampledAtMs = source.InputSampledAtMs;
        NowSec = source.NowSec;
        TriggerPriority = source.TriggerPriority;
        SolveOriginTimeSec = source.SolveOriginTimeSec;
        ExtrapolatedSelfXZ = source.ExtrapolatedSelfXZ;
        HasExplicitSolveOrigin = source.HasExplicitSolveOrigin;
        EstimatedSolveLatencySec = source.EstimatedSolveLatencySec;
        SelfPositionXZ = source.SelfPositionXZ;
        SelfVelocityXZ = source.SelfVelocityXZ;
        SelfFacingRad = source.SelfFacingRad;
        MoveSpeedYalmsPerSec = source.MoveSpeedYalmsPerSec;
        IsCasting = source.IsCasting;
        RemainingCastSec = source.RemainingCastSec;
        SlidecastWindowActive = source.SlidecastWindowActive;
        SprintCooldownRemainingSec = source.SprintCooldownRemainingSec;
        SprintBuffRemainingSec = source.SprintBuffRemainingSec;
        AnimationLockRemainingSec = source.AnimationLockRemainingSec;
        GcdRemainingSec = source.GcdRemainingSec;
        HasObservedAntiKnockbackImmunity = source.HasObservedAntiKnockbackImmunity;
        AntiKnockbackImmunityRemainingSec = source.AntiKnockbackImmunityRemainingSec;
        SprintReservedByTimeline = source.SprintReservedByTimeline;
        SelfPartyPosition = source.SelfPartyPosition;
        Goal = source.Goal;
        LatencyBudget = source.LatencyBudget;
        SolverConfig = source.SolverConfig;
        ArenaSummary = source.ArenaSummary;
        StillnessWindow = source.StillnessWindow;

        AllyCount = Math.Clamp(source.AllyCount, 0, MaxAllies);
        if (AllyCount > 0)
            Array.Copy(source.Allies, Allies, AllyCount);

        HazardCount = Math.Clamp(source.HazardCount, 0, MaxHazards);
        if (HazardCount > 0)
            Array.Copy(source.Hazards, Hazards, HazardCount);

        ForbiddenArcCount = Math.Clamp(source.ForbiddenArcCount, 0, MaxForbiddenArcs);
        if (ForbiddenArcCount > 0)
            Array.Copy(source.ForbiddenArcs, ForbiddenArcs, ForbiddenArcCount);

        SlotAssignmentCount = Math.Clamp(source.SlotAssignmentCount, 0, MaxAllies);
        if (SlotAssignmentCount > 0)
            Array.Copy(source.SlotAssignments, SlotAssignments, SlotAssignmentCount);

        HasMultiStageChoreography = source.HasMultiStageChoreography;
        if (HasMultiStageChoreography)
            ChoreographyProblem.CopyFrom(source.ChoreographyProblem);
        else
            ChoreographyProblem.StageCount = 0;
    }

    /// <summary>转换为 v1 <see cref="SolverPlayerState"/> 供回退或基础内核复用。</summary>
    public SolverPlayerState ToSolverPlayerState(bool useExtrapolatedPosition = false) => new()
    {
        Position = useExtrapolatedPosition ? ExtrapolatedSelfXZ : SelfPositionXZ,
        MoveSpeedYalmsPerSec = MoveSpeedYalmsPerSec > 0.1f ? MoveSpeedYalmsPerSec : 6.0f,
        IsCasting = IsCasting,
        RemainingCastSec = RemainingCastSec,
        SlidecastWindowActive = SlidecastWindowActive,
        HasObservedAntiKnockbackImmunity = HasObservedAntiKnockbackImmunity,
        AntiKnockbackImmunityRemainingSec = AntiKnockbackImmunityRemainingSec
    };
}

/// <summary>
/// 预分配固定容量的已承诺时间参数化轨迹方案（跨线程三缓冲传递，稳态 0 B GC）。
/// 支持 <see cref="EvaluateAt"/> O(1) 插值查询与 C0 原子切换。
/// </summary>
public sealed class CommittedTrajectoryPlan
{
    /// <summary>最大预分配轨迹段数。</summary>
    public const int MaxSegments = 32;

    /// <summary>最大预分配多阶段锚点数。</summary>
    public const int MaxStageAnchors = 16;

    /// <summary>最大预分配 8 人槽位分配快照数。</summary>
    public const int MaxSlotAssignments = 8;

    /// <summary>最大预分配凝视禁止弧数。</summary>
    public const int MaxForbiddenArcs = 8;

    /// <summary>预分配轨迹段数组（按时间单调递增）。</summary>
    public readonly TrajectorySegment[] Segments = new TrajectorySegment[MaxSegments];

    /// <summary>有效轨迹段数量（<c>0..MaxSegments</c>）。</summary>
    public int SegmentCount;

    /// <summary>预分配多阶段锚点数组。</summary>
    public readonly TacticalStageAnchor[] StageAnchors = new TacticalStageAnchor[MaxStageAnchors];

    /// <summary>有效阶段锚点数量（<c>0..MaxStageAnchors</c>）。</summary>
    public int StageAnchorCount;

    /// <summary>预分配 8 人槽位分配快照数组。</summary>
    public readonly TacticalSlotAssignment[] SlotAssignments = new TacticalSlotAssignment[MaxSlotAssignments];

    /// <summary>有效槽位分配数量（<c>0..MaxSlotAssignments</c>）。</summary>
    public int SlotAssignmentCount;

    /// <summary>预分配凝视禁止弧数组。</summary>
    public readonly ForbiddenFacingArc[] ForbiddenArcs = new ForbiddenFacingArc[MaxForbiddenArcs];

    /// <summary>有效凝视禁止弧数量（<c>0..MaxForbiddenArcs</c>）。</summary>
    public int ForbiddenArcCount;

    /// <summary>疾跑规划指令。</summary>
    public SprintPlanDirective SprintDirective;

    /// <summary>热病 / 冻结 / 凝视禁止弧等特殊机制标记位。</summary>
    public TacticalSpecialModeFlags SpecialModeFlags;

    /// <summary>静止 / 热病时间窗规约。</summary>
    public StillnessWindowSpec StillnessWindow;

    /// <summary>求解命中的层级。</summary>
    public SolveTier Tier;

    /// <summary>是否判定物理不可步行逃生。</summary>
    public bool IsUnavoidable;

    /// <summary>是否建议宿主开启防击退技能。</summary>
    public bool WantAntiKnockback;

    /// <summary>是否必须立即打断读条保命。</summary>
    public bool MustInterruptCast;

    /// <summary>距离必须开始移动的宽裕时长（秒）。</summary>
    public float TimeUntilMandatoryMoveSec = float.PositiveInfinity;

    /// <summary>求解基准输入时刻（秒）。</summary>
    public float SolvedAtSec;

    /// <summary>轨迹承诺生效（C0 切换）逻辑时刻 <c>t_commit</c>（秒）。</summary>
    public float CommitAtSec;

    /// <summary>所属战斗/阶段纪元号。</summary>
    public ulong Epoch;

    /// <summary>所属提交代际号。</summary>
    public long Generation;

    /// <summary>对应输入快照的主线程采样单调时间戳（毫秒，供陈旧性校验）。</summary>
    public long InputSampledAtMs;

    /// <summary>后台求解实际耗时（微秒）。</summary>
    public long SolveDurationMicroseconds;

    /// <summary>诊断统计：评估候选点数。</summary>
    public int EvaluatedCandidates;

    /// <summary>诊断统计：SIPP 展开节点数。</summary>
    public int ExpandedSippNodes;

    /// <summary>本次求解是否被更高优事件抢占取消。</summary>
    public bool WasPreempted;

    /// <summary>当前方案是否有效可执行。</summary>
    public bool IsValid;

    /// <summary>清空本方案槽全部字段与计数（不释放预分配数组，0 B 分配）。</summary>
    public void Clear()
    {
        SegmentCount = 0;
        StageAnchorCount = 0;
        SlotAssignmentCount = 0;
        ForbiddenArcCount = 0;
        SprintDirective = default;
        SpecialModeFlags = TacticalSpecialModeFlags.None;
        StillnessWindow = default;
        Tier = SolveTier.None;
        IsUnavoidable = false;
        WantAntiKnockback = false;
        MustInterruptCast = false;
        TimeUntilMandatoryMoveSec = float.PositiveInfinity;
        SolvedAtSec = 0f;
        CommitAtSec = 0f;
        Epoch = 0;
        Generation = 0;
        InputSampledAtMs = 0;
        SolveDurationMicroseconds = 0;
        EvaluatedCandidates = 0;
        ExpandedSippNodes = 0;
        WasPreempted = false;
        IsValid = false;
    }

    /// <summary>从另一方案槽原地深拷贝全部轨迹与诊断数据（0 B 堆分配）。</summary>
    public void CopyFrom(CommittedTrajectoryPlan source)
    {
        SegmentCount = Math.Clamp(source.SegmentCount, 0, MaxSegments);
        if (SegmentCount > 0)
            Array.Copy(source.Segments, Segments, SegmentCount);

        StageAnchorCount = Math.Clamp(source.StageAnchorCount, 0, MaxStageAnchors);
        if (StageAnchorCount > 0)
            Array.Copy(source.StageAnchors, StageAnchors, StageAnchorCount);

        SlotAssignmentCount = Math.Clamp(source.SlotAssignmentCount, 0, MaxSlotAssignments);
        if (SlotAssignmentCount > 0)
            Array.Copy(source.SlotAssignments, SlotAssignments, SlotAssignmentCount);

        ForbiddenArcCount = Math.Clamp(source.ForbiddenArcCount, 0, MaxForbiddenArcs);
        if (ForbiddenArcCount > 0)
            Array.Copy(source.ForbiddenArcs, ForbiddenArcs, ForbiddenArcCount);

        SprintDirective = source.SprintDirective;
        SpecialModeFlags = source.SpecialModeFlags;
        StillnessWindow = source.StillnessWindow;
        Tier = source.Tier;
        IsUnavoidable = source.IsUnavoidable;
        WantAntiKnockback = source.WantAntiKnockback;
        MustInterruptCast = source.MustInterruptCast;
        TimeUntilMandatoryMoveSec = source.TimeUntilMandatoryMoveSec;
        SolvedAtSec = source.SolvedAtSec;
        CommitAtSec = source.CommitAtSec;
        Epoch = source.Epoch;
        Generation = source.Generation;
        InputSampledAtMs = source.InputSampledAtMs;
        SolveDurationMicroseconds = source.SolveDurationMicroseconds;
        EvaluatedCandidates = source.EvaluatedCandidates;
        ExpandedSippNodes = source.ExpandedSippNodes;
        WasPreempted = source.WasPreempted;
        IsValid = source.IsValid;
    }

    /// <summary>
    /// 在逻辑时刻 <paramref name="nowSec"/> 对已承诺时间参数化轨迹执行 O(1) 插值查询（二分检索 ≤ 5 步，0 B 分配）。
    /// </summary>
    public bool EvaluateAt(float nowSec, out TrajectorySample sample)
    {
        var count = Math.Clamp(SegmentCount, 0, MaxSegments);
        if (!IsValid || count == 0)
        {
            sample = default;
            return false;
        }

        ref readonly var first = ref Segments[0];
        if (nowSec <= CommitAtSec)
        {
            var firstDur = first.ArriveAtSec - CommitAtSec;
            var initialVel = firstDur > 1e-5f && first.MoveMode != TrajectoryMoveMode.Wait && first.MoveMode != TrajectoryMoveMode.Stop
                ? (first.EndXZ - first.StartXZ) / firstDur
                : Vector2.Zero;
            sample = new TrajectorySample
            {
                IsValid = true,
                PositionXZ = first.StartXZ,
                VelocityXZ = initialVel,
                MoveMode = first.MoveMode,
                IsWaiting = first.MoveMode == TrajectoryMoveMode.Wait,
                HasFacingLock = first.HasFacingLock,
                LockedFacingRad = first.LockedFacingRad,
                StageIndex = first.StageIndex,
                RequiresSprint = first.RequiresSprint,
                SegmentIndex = 0,
                IsCompleted = false
            };
            return true;
        }

        // 在最多 32 段上做二分检索：找到首个满足 EffectiveDepartSec >= nowSec 的段。
        var lo = 0;
        var hi = count - 1;
        var matched = count;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            ref readonly var seg = ref Segments[mid];
            var departSec = MathF.Max(seg.ArriveAtSec, seg.DepartAtSec);
            if (nowSec <= departSec)
            {
                matched = mid;
                hi = mid - 1;
            }
            else
            {
                lo = mid + 1;
            }
        }

        if (matched >= count)
        {
            ref readonly var last = ref Segments[count - 1];
            sample = new TrajectorySample
            {
                IsValid = true,
                PositionXZ = last.EndXZ,
                VelocityXZ = Vector2.Zero,
                MoveMode = TrajectoryMoveMode.Stop,
                IsWaiting = false,
                HasFacingLock = last.HasFacingLock,
                LockedFacingRad = last.LockedFacingRad,
                StageIndex = last.StageIndex,
                RequiresSprint = false,
                SegmentIndex = count - 1,
                IsCompleted = true
            };
            return true;
        }

        ref readonly var active = ref Segments[matched];
        var segStartSec = matched == 0
            ? CommitAtSec
            : MathF.Max(Segments[matched - 1].ArriveAtSec, Segments[matched - 1].DepartAtSec);

        if (nowSec < active.ArriveAtSec && active.MoveMode != TrajectoryMoveMode.Wait)
        {
            var moveDur = active.ArriveAtSec - segStartSec;
            var alpha = moveDur > 1e-5f ? Math.Clamp((nowSec - segStartSec) / moveDur, 0f, 1f) : 1f;
            var pos = Vector2.Lerp(active.StartXZ, active.EndXZ, alpha);
            var vel = moveDur > 1e-5f ? (active.EndXZ - active.StartXZ) / moveDur : Vector2.Zero;
            sample = new TrajectorySample
            {
                IsValid = true,
                PositionXZ = pos,
                VelocityXZ = vel,
                MoveMode = active.MoveMode,
                IsWaiting = false,
                HasFacingLock = active.HasFacingLock,
                LockedFacingRad = active.LockedFacingRad,
                StageIndex = active.StageIndex,
                RequiresSprint = active.RequiresSprint,
                SegmentIndex = matched,
                IsCompleted = false
            };
            return true;
        }

        var isWaitInterval = active.MoveMode == TrajectoryMoveMode.Wait
            || active.DepartAtSec > active.ArriveAtSec + 1e-4f;
        sample = new TrajectorySample
        {
            IsValid = true,
            PositionXZ = active.EndXZ,
            VelocityXZ = Vector2.Zero,
            MoveMode = isWaitInterval ? TrajectoryMoveMode.Wait : active.MoveMode,
            IsWaiting = isWaitInterval,
            HasFacingLock = active.HasFacingLock,
            LockedFacingRad = active.LockedFacingRad,
            StageIndex = active.StageIndex,
            RequiresSprint = active.RequiresSprint,
            SegmentIndex = matched,
            IsCompleted = false
        };
        return true;
    }
}
