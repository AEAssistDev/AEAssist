using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.ImGuiEx.Controls;

namespace AEAssist4.Trust;

/// <summary>
/// 2D 战术雷达当前渲染的地形区域类型。
/// </summary>
public enum RadarAreaKind : byte
{
    /// <summary>未初始化或无有效地形边界。</summary>
    None = 0,

    /// <summary>Boss 精确场地边界（圆形 / 旋转矩形 / 凸多边形 / 带洞组合场地）。</summary>
    BossArena = 1,

    /// <summary>迷宫走廊滚动局部可行走位图（16×16 格，1.5y 分辨率）。</summary>
    CorridorPatch = 2
}

/// <summary>
/// 2D 战术雷达单条危险原语的协同三态可视化状态。
/// </summary>
public enum RadarCoopState : byte
{
    /// <summary>非队友引导协同危险（常规静态或自身引导危险）。</summary>
    None = 0,

    /// <summary>信任引导者：虚线黄青轮廓，不打断站桩。</summary>
    TrustOwner = 1,

    /// <summary>预备滑步：脉冲琥珀边框，提示滑步逃生方向。</summary>
    AlertPrepare = 2,

    /// <summary>硬兜底撤离：实心高危红区，已升级为硬禁区。</summary>
    FallbackEvade = 3
}

/// <summary>
/// 2D 战术雷达近战期望身位扇区（与宿主 <c>MeleePositionalAdvisor</c> 编码保持一致）。
/// </summary>
public enum RadarPositionalSector : byte
{
    /// <summary>无身位要求。</summary>
    None = 0,

    /// <summary>背面身位。</summary>
    Rear = 1,

    /// <summary>侧面身位（左右双侧）。</summary>
    Flank = 2,

    /// <summary>正面身位。</summary>
    Front = 3
}

/// <summary>
/// 2D 战术雷达活跃危险原语值快照（固定字段，零堆分配）。
/// </summary>
public readonly struct RadarHazardEntry
{
    /// <summary>原语稳定标识。</summary>
    public uint HazardId { get; init; }

    /// <summary>几何形状类别。</summary>
    public HazardKind Kind { get; init; }

    /// <summary>归属确定性层级。</summary>
    public HazardCertainty Certainty { get; init; }

    /// <summary>主原点世界坐标（X, Z）。</summary>
    public Vector2 Origin { get; init; }

    /// <summary>次坐标参数（胶囊终点或击退场地中心）。</summary>
    public Vector2 SecondaryPoint { get; init; }

    /// <summary>朝向弧度（FFXIV 约定 <c>(sin f, cos f)</c>）。</summary>
    public float FacingRadians { get; init; }

    /// <summary>主尺寸（半径 / 外径 / 前向长度 / 击退距离）。</summary>
    public float Param1 { get; init; }

    /// <summary>次尺寸（内径 / 半角弧度 / 半宽 / 场地有效参数 1）。</summary>
    public float Param2 { get; init; }

    /// <summary>第三尺寸（矩形后向长度 / 扇环半角 / 场地有效参数 2）。</summary>
    public float Param3 { get; init; }

    /// <summary>击退解析逆像子模式（仅 <see cref="HazardKind.KnockbackPreImage"/> 有效）。</summary>
    public KnockbackPreImageMode KnockbackMode { get; init; }

    /// <summary>距离危险生效的剩余秒数（≤ 0 表示正在生效）。</summary>
    public float RemainingSec { get; init; }

    /// <summary>危险持续总秒数。</summary>
    public float DurationSec { get; init; }

    /// <summary>协同三态可视化状态。</summary>
    public RadarCoopState CoopState { get; init; }

    /// <summary>引导者实体 ID（无引导者时为 0）。</summary>
    public ulong OwnerEntityId { get; init; }

    /// <summary>距 SRD 最后安全撤离截止时间的剩余秒数（非协同原语时为 <see cref="float.PositiveInfinity"/>）。</summary>
    public float TimeUntilSrdSec { get; init; }

    /// <summary>是否物理上不可靠步行逃脱。</summary>
    public bool UnavoidableByWalking { get; init; }

    /// <summary>可选静态本地化提示键（零分配常量键）。</summary>
    public string? HintKey { get; init; }

    /// <summary>从求解器原语与可选协同元信息构造雷达危险条目（零堆分配）。</summary>
    public static RadarHazardEntry FromPrimitive(
        in HazardPrimitive primitive,
        float nowSec,
        RadarCoopState coopState = RadarCoopState.None,
        float timeUntilSrdSec = float.PositiveInfinity,
        bool unavoidableByWalking = false,
        string? hintKey = null)
    {
        var snap = primitive.IsMovingOrRotating ? primitive.AtTime(nowSec) : primitive;
        return new RadarHazardEntry
        {
            HazardId = snap.Id,
            Kind = snap.Kind,
            Certainty = snap.Certainty,
            Origin = snap.Origin,
            SecondaryPoint = snap.SecondaryPoint,
            FacingRadians = snap.FacingRadians,
            Param1 = snap.Param1,
            Param2 = snap.Param2,
            Param3 = snap.Param3,
            KnockbackMode = snap.KnockbackMode,
            RemainingSec = snap.StartSec - nowSec,
            DurationSec = MathF.Max(0f, snap.EndSec - snap.StartSec),
            CoopState = coopState,
            OwnerEntityId = snap.OwnerEntityId,
            TimeUntilSrdSec = timeUntilSrdSec,
            UnavoidableByWalking = unavoidableByWalking,
            HintKey = hintKey
        };
    }

    /// <summary>将协同求解器的三态枚举映射为雷达可视化枚举。</summary>
    public static RadarCoopState MapCoopState(CooperativeHazardState state) => state switch
    {
        CooperativeHazardState.TrustOwner => RadarCoopState.TrustOwner,
        CooperativeHazardState.AlertPrepare => RadarCoopState.AlertPrepare,
        CooperativeHazardState.FallbackEvade => RadarCoopState.FallbackEvade,
        _ => RadarCoopState.None
    };
}

/// <summary>
/// 2D 战术雷达耦合连线距离带健康状态（用于红/绿/琥珀三态着色与形态区分）。
/// </summary>
public enum RadarTetherBandStatus : byte
{
    /// <summary>当前距离位于 <c>[d_min, d_max]</c> 安全区间内（绿色）。</summary>
    Normal = 0,

    /// <summary>当前距离临近安全带边界（琥珀色预警）。</summary>
    Warning = 1,

    /// <summary>当前距离超出 <c>[d_min, d_max]</c> 违规（红色高危）。</summary>
    Violated = 2
}

/// <summary>
/// 2D 战术雷达单条动态耦合连线与距离带快照（值类型，预分配 16 槽，零堆分配）。
/// </summary>
public readonly struct RadarTetherLink
{
    /// <summary>连线起点世界坐标（X, Z）。</summary>
    public Vector2 SourceXZ { get; init; }

    /// <summary>连线终点世界坐标（X, Z）。</summary>
    public Vector2 TargetXZ { get; init; }

    /// <summary>两端当前水平距离（yalms）。</summary>
    public float CurrentDist { get; init; }

    /// <summary>允许最小距离下界 <c>d_min</c>（yalms）。</summary>
    public float MinDist { get; init; }

    /// <summary>允许最大距离上界 <c>d_max</c>（yalms；无上限时为 <see cref="float.PositiveInfinity"/>）。</summary>
    public float MaxDist { get; init; }

    /// <summary>距离带安全状态（绿/琥珀/红）。</summary>
    public RadarTetherBandStatus BandStatus { get; init; }

    /// <summary>根据当前距离与区间 <c>[minDist, maxDist]</c> 推导距离带状态（含 1.0y 边界预警带）。</summary>
    public static RadarTetherBandStatus ClassifyBandStatus(float currentDist, float minDist, float maxDist, float warnMarginYalms = 1.0f)
    {
        var hasMin = float.IsFinite(minDist) && minDist > 0f;
        var hasMax = float.IsFinite(maxDist) && maxDist > 0f;
        if ((hasMin && currentDist < minDist) || (hasMax && currentDist > maxDist))
            return RadarTetherBandStatus.Violated;

        if ((hasMin && currentDist < minDist + warnMarginYalms) || (hasMax && currentDist > maxDist - warnMarginYalms))
            return RadarTetherBandStatus.Warning;

        return RadarTetherBandStatus.Normal;
    }
}

/// <summary>
/// 2D 战术雷达多阶段运动会路径编号航点快照（值类型，预分配 16 槽，零堆分配）。
/// </summary>
public readonly struct RadarStageWaypoint
{
    /// <summary>阶段目标点世界坐标（X, Z）。</summary>
    public Vector2 Position { get; init; }

    /// <summary>阶段序号（0 基，显示时编号为 <c>StageIndex + 1</c>）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>预计抵达时刻（秒）。</summary>
    public float ArriveAtSec { get; init; }

    /// <summary>在锚点驻留等待时长（秒）。</summary>
    public float DwellSec { get; init; }

    /// <summary>阶段动作标记位。</summary>
    public byte ActionFlags { get; init; }

    /// <summary>该航点是否为 <c>Return</c> 回返锚点。</summary>
    public bool IsReturnAnchor { get; init; }

    /// <summary>该阶段是否存在朝向锁定要求。</summary>
    public bool HasFacingLock { get; init; }

    /// <summary>阶段锁定朝向弧度。</summary>
    public float LockedFacingRad { get; init; }
}

/// <summary>
/// 2D 战术雷达持久空间地标与脚本标注快照（值类型，预分配 32 槽，零堆分配，如绝巴哈 <c>NL-1/NL-2/NL-3</c>）。
/// </summary>
public readonly struct RadarLandmarkEntry
{
    /// <summary>标注稳定 ID。</summary>
    public uint Id { get; init; }

    /// <summary>标注类别编码（对应 <c>SdkRadarMarkerKind</c>：0=Landmark, 1=Waypoint, 2=TextHint, 3=LineLink, 4=CircleRing）。</summary>
    public byte Kind { get; init; }

    /// <summary>主世界坐标（X, Z）。</summary>
    public Vector2 PosXZ { get; init; }

    /// <summary>终点世界坐标（仅连线标注使用）。</summary>
    public Vector2 SecondaryXZ { get; init; }

    /// <summary>圆半径（雅尔姆）。</summary>
    public float RadiusYalms { get; init; }

    /// <summary>可选 RGBA 打包颜色（0 表示由雷达主题配色）。</summary>
    public uint ColorRgba { get; init; }

    /// <summary>ASCII 短标签（如 "NL-1"）。</summary>
    public string? Label { get; init; }
}

/// <summary>
/// 2D 战术雷达队友实体值快照（固定字段，零堆分配）。
/// </summary>
public readonly struct RadarAllyEntry
{
    /// <summary>实体唯一标识。</summary>
    public ulong EntityId { get; init; }

    /// <summary>当前世界坐标（X, Z）。</summary>
    public Vector2 Position { get; init; }

    /// <summary>当前朝向弧度。</summary>
    public float FacingRadians { get; init; }

    /// <summary>职能类别。</summary>
    public JobRole Role { get; init; }

    /// <summary>是否为亲信/剧情辅助 NPC。</summary>
    public bool IsNpcBuddy { get; init; }

    /// <summary>是否为当前活跃动态机制的引导者。</summary>
    public bool IsMechanicOwner { get; init; }

    /// <summary>是否正在读条。</summary>
    public bool IsCasting { get; init; }

    /// <summary>是否处于死亡/眩晕/冰冻等失能状态。</summary>
    public bool IsIncapacitated { get; init; }

    /// <summary>Layer 2 组合求解器分配的 8 人职能槽位。</summary>
    public PartyPosition AssignedSlot { get; init; }

    /// <summary>是否已分配有效归位锚点（用于在 Channel 2 绘制归位虚线）。</summary>
    public bool HasAssignedAnchor { get; init; }

    /// <summary>Layer 2 分配的归位锚点世界坐标（X, Z）。</summary>
    public Vector2 AssignedAnchorXZ { get; init; }

    /// <summary>
    /// 计算队友的 5 级显示优先级（0=当前机制引导者、1=读条法系/治疗锚点、2=近战/坦克、3=其余正常队友、4=失能队友）。
    /// </summary>
    public byte ResolvePriorityLevel()
    {
        if (IsIncapacitated)
            return 4;
        if (IsMechanicOwner)
            return 0;
        if (IsCasting && Role is JobRole.MagicDps or JobRole.Healer)
            return 1;
        if (Role is JobRole.Tank or JobRole.MeleeDps)
            return 2;
        return 3;
    }
}

/// <summary>
/// 2D 战术雷达当前主目标 Boss 实体快照（零堆分配）。
/// </summary>
public readonly struct RadarBossEntry
{
    /// <summary>当前是否存在有效 Boss 目标。</summary>
    public bool HasBoss { get; init; }

    /// <summary>Boss 实体 ID。</summary>
    public ulong EntityId { get; init; }

    /// <summary>Boss 世界坐标（X, Z）。</summary>
    public Vector2 Position { get; init; }

    /// <summary>Boss 朝向弧度。</summary>
    public float FacingRadians { get; init; }

    /// <summary>Boss 目标圈半径（yalms）。</summary>
    public float HitboxRadiusYalms { get; init; }

    /// <summary>Boss 是否为无身位全向目标。</summary>
    public bool IsOmnidirectional { get; init; }
}

/// <summary>
/// 2D 战术雷达规划路径与避险意图快照（标量字段部分；折线顶点存于 <see cref="RadarRenderSnapshot.PathPoints"/>）。
/// </summary>
public readonly struct RadarPlanSnapshot
{
    /// <summary>求解器是否指示需要执行位移。</summary>
    public bool NeedsMove { get; init; }

    /// <summary>是否存在有效最终安全目标点。</summary>
    public bool HasTargetPoint { get; init; }

    /// <summary>最终安全目标点世界坐标（X, Z）。</summary>
    public Vector2 TargetPoint { get; init; }

    /// <summary>最终安全目标点世界高度 Y（供 3D 贴地投影使用）。</summary>
    public float TargetPointY { get; init; }

    /// <summary>是否处于紧急撤离状态（用于 3D 紧急撤离指引线与高亮提示）。</summary>
    public bool IsUrgentEvade { get; init; }

    /// <summary>路径中是否包含 SIPP 原地等待点（如 Exaflare 踩尾穿行）。</summary>
    public bool HasSippWait { get; init; }

    /// <summary>SIPP 原地等待点世界坐标（X, Z）。</summary>
    public Vector2 SippWaitPoint { get; init; }

    /// <summary>SIPP 等待剩余秒数。</summary>
    public float SippWaitDurationSec { get; init; }

    /// <summary>建议滑步微移单位向量（无建议时为 <see cref="Vector2.Zero"/>）。</summary>
    public Vector2 SlidecastDirection { get; init; }

    /// <summary>近战期望身位扇区。</summary>
    public RadarPositionalSector DesiredPositional { get; init; }

    /// <summary>距离必须开始移动的剩余宽裕秒数。</summary>
    public float TimeUntilMandatoryMoveSec { get; init; }

    /// <summary>轨迹是否包含冲刺推荐触发点。</summary>
    public bool HasSprintTrigger { get; init; }

    /// <summary>冲刺推荐触发点世界坐标（X, Z）。</summary>
    public Vector2 SprintTriggerPoint { get; init; }

    /// <summary>距离冲刺推荐触发时刻的剩余秒数。</summary>
    public float SprintTriggerInSec { get; init; }

    /// <summary>冲刺冷却当前是否被时间轴 63s 硬性机制预留封锁。</summary>
    public bool SprintReservedByTimeline { get; init; }

    /// <summary>冲刺剩余冷却时长（秒；≤0 表示就绪）。</summary>
    public float SprintCooldownSec { get; init; }

    /// <summary>冲刺 Buff（StatusId=50）剩余持续时长（秒；&gt;0 表示激活中）。</summary>
    public float SprintBuffRemainingSec { get; init; }

    /// <summary>是否存在活跃的 <c>Return</c> 回返锚点。</summary>
    public bool HasReturnAnchor { get; init; }

    /// <summary>活跃 <c>Return</c> 回返锚点世界坐标（X, Z）。</summary>
    public Vector2 ReturnAnchorPoint { get; init; }
}

/// <summary>
/// 2D 战术雷达单帧求解统计信息（用于标题/状态条零分配诊断展示）。
/// </summary>
public readonly struct RadarSolveStats
{
    /// <summary>本次求解最终命中层级（L0/L1/L2/Unavoidable）。</summary>
    public SolveTier Tier { get; init; }

    /// <summary>本次主线程求解或实时护栏耗时（微秒）。</summary>
    public long ElapsedMicroseconds { get; init; }

    /// <summary>当前小队协同模式（亲信 NPC / 真人高难小队）。</summary>
    public PartyPlayMode PartyMode { get; init; }

    /// <summary>L0/L2 评估候选点数。</summary>
    public int EvaluatedCandidates { get; init; }

    /// <summary>L1 SIPP 展开节点数。</summary>
    public int ExpandedSippNodes { get; init; }

    /// <summary>L2 窄缝重搜次数。</summary>
    public int NarrowGapRetries { get; init; }

    /// <summary>v2 后台异步求解器是否处于启用态。</summary>
    public bool AsyncSolverActive { get; init; }

    /// <summary>最近一次后台高精度求解耗时（微秒）。</summary>
    public long AsyncComputeMicroseconds { get; init; }

    /// <summary>当前已承诺方案的输入快照陈旧度（毫秒）。</summary>
    public long SnapshotStalenessMs { get; init; }

    /// <summary>当前生效网络延迟预算（毫秒，硬钳制 ≤ 150ms）。</summary>
    public float EffectiveLatencyMs { get; init; }

    /// <summary>当前生效承诺轨迹的代际序号。</summary>
    public long CommittedGeneration { get; init; }

    /// <summary>主线程同步实时护栏是否正在执行 L0 Reflex 兜底接管。</summary>
    public bool GuardFallbackActive { get; init; }
}

/// <summary>
/// 2D 战术雷达单帧固定容量零分配渲染快照。
/// 所有内部数组在构造期一次性预分配；每帧仅由框架线程在雷达可见时就地覆写（或配合 <see cref="RadarSnapshotDoubleBuffer"/> 双缓冲切换），
/// 渲染器只读消费，全程 0 B 堆分配，严禁在渲染期触碰求解器或 Navex IPC。
/// </summary>
public sealed class RadarRenderSnapshot
{
    /// <summary>单帧最多记录的活跃危险原语条数（对齐 64-bit <c>HazardMask</c>）。</summary>
    public const int MaxHazards = 64;

    /// <summary>L1/L2 最终规划路径折线最大顶点数。</summary>
    public const int MaxPathPoints = 32;

    /// <summary>小队队友实体最大条数（覆盖 8 人高难小队）。</summary>
    public const int MaxAllies = 8;

    /// <summary>动态耦合连线最大预分配条数。</summary>
    public const int MaxTetherLinks = 16;

    /// <summary>多阶段路径编号航点最大预分配条数。</summary>
    public const int MaxStageWaypoints = 16;

    /// <summary>持久空间地标与脚本标注最大预分配条数（对齐 <c>EncounterBlackboard.MaxSpatialMarkers</c>）。</summary>
    public const int MaxLandmarks = 32;

    /// <summary>走廊滚动可行走位图边长格数。</summary>
    public const int CorridorGridSide = RollingWalkablePatch.GridSide;

    /// <summary>走廊滚动可行走位图总格数（256 格）。</summary>
    public const int CorridorCellCount = RollingWalkablePatch.CellCount;

    private readonly WalkableCellState[] _corridorCells = new WalkableCellState[CorridorCellCount];
    private readonly RadarHazardEntry[] _hazards = new RadarHazardEntry[MaxHazards];
    private readonly Vector2[] _pathPoints = new Vector2[MaxPathPoints];
    private readonly RadarAllyEntry[] _allies = new RadarAllyEntry[MaxAllies];
    private readonly RadarTetherLink[] _tetherLinks = new RadarTetherLink[MaxTetherLinks];
    private readonly RadarStageWaypoint[] _stageWaypoints = new RadarStageWaypoint[MaxStageWaypoints];
    private readonly RadarLandmarkEntry[] _landmarks = new RadarLandmarkEntry[MaxLandmarks];

    /// <summary>该快照对应的单调时间戳（毫秒）。</summary>
    public long FrameTimestampMs { get; private set; }

    /// <summary>该快照对应的求解基准时刻（秒，用于脉冲动画相位等确定性计算）。</summary>
    public float NowSec { get; private set; }

    /// <summary>当前区域类型（Boss 精确场地或走廊滚动位图）。</summary>
    public RadarAreaKind AreaKind { get; private set; }

    /// <summary>Boss 精确场地边界（仅 <see cref="AreaKind"/> 为 <see cref="RadarAreaKind.BossArena"/> 时有效）。</summary>
    public ArenaBounds Arena { get; private set; } = ArenaBounds.CreateUnbounded();

    /// <summary>是否已复制有效的走廊局部可行走位图。</summary>
    public bool HasCorridorPatch { get; private set; }

    /// <summary>走廊位图 (0, 0) 格的左下角世界坐标（X, Z）。</summary>
    public Vector2 CorridorOriginMin { get; private set; }

    /// <summary>走廊位图单格边长（yalms）。</summary>
    public float CorridorCellSizeYalms { get; private set; } = RollingWalkablePatch.CellSizeYalms;

    /// <summary>走廊滚动可行走位图只读副本（行主序 <c>gz * 16 + gx</c>）。</summary>
    public ReadOnlySpan<WalkableCellState> CorridorCells => _corridorCells;

    /// <summary>当前活跃危险原语数量（不超过 <see cref="MaxHazards"/>）。</summary>
    public int HazardCount { get; private set; }

    /// <summary>当前活跃危险原语只读切片。</summary>
    public ReadOnlySpan<RadarHazardEntry> Hazards => _hazards.AsSpan(0, HazardCount);

    /// <summary>当前规划路径折线顶点数（不超过 <see cref="MaxPathPoints"/>）。</summary>
    public int PathPointCount { get; private set; }

    /// <summary>当前规划路径折线只读切片。</summary>
    public ReadOnlySpan<Vector2> PathPoints => _pathPoints.AsSpan(0, PathPointCount);

    /// <summary>当前小队队友实体数（不超过 <see cref="MaxAllies"/>）。</summary>
    public int AllyCount { get; private set; }

    /// <summary>当前小队队友实体只读切片。</summary>
    public ReadOnlySpan<RadarAllyEntry> Allies => _allies.AsSpan(0, AllyCount);

    /// <summary>当前动态耦合连线数量（不超过 <see cref="MaxTetherLinks"/>）。</summary>
    public int TetherLinkCount { get; private set; }

    /// <summary>当前动态耦合连线只读切片。</summary>
    public ReadOnlySpan<RadarTetherLink> TetherLinks => _tetherLinks.AsSpan(0, TetherLinkCount);

    /// <summary>当前多阶段路径编号航点数量（不超过 <see cref="MaxStageWaypoints"/>）。</summary>
    public int StageWaypointCount { get; private set; }

    /// <summary>当前多阶段路径编号航点只读切片。</summary>
    public ReadOnlySpan<RadarStageWaypoint> StageWaypoints => _stageWaypoints.AsSpan(0, StageWaypointCount);

    /// <summary>当前持久空间地标数量（不超过 <see cref="MaxLandmarks"/>）。</summary>
    public int LandmarkCount { get; private set; }

    /// <summary>当前持久空间地标只读切片（零分配）。</summary>
    public ReadOnlySpan<RadarLandmarkEntry> Landmarks => _landmarks.AsSpan(0, LandmarkCount);

    /// <summary>当前活跃 Boss 机制模块键名（未激活时为空）。</summary>
    public string? EncounterModuleKey { get; private set; }

    /// <summary>当前活跃 <c>EncounterStateMachine</c> 阶段 ID（未激活时为空）。</summary>
    public string? EncounterPhaseId { get; private set; }

    /// <summary>当前活跃 <c>EncounterStateMachine</c> 状态名（未激活时为空）。</summary>
    public string? EncounterStateName { get; private set; }

    /// <summary>当前活跃流式副本流程节点 ID（未激活时为空）。</summary>
    public string? FlowNodeId { get; private set; }

    /// <summary>当前主目标 Boss 实体快照。</summary>
    public RadarBossEntry Boss { get; private set; }

    /// <summary>玩家自身世界坐标（X, Z）。</summary>
    public Vector2 SelfPosition { get; private set; }

    /// <summary>玩家自身世界高度 Y（供 3D 贴地投影使用）。</summary>
    public float SelfPositionY { get; private set; }

    /// <summary>玩家自身朝向弧度。</summary>
    public float SelfFacingRadians { get; private set; }

    /// <summary>当前相机水平方位角（弧度，用于 <see cref="RadarOrientationMode.CameraUp"/> 模式）。</summary>
    public float CameraAzimuthRadians { get; private set; }

    /// <summary>当前规划路径与避险意图标量快照。</summary>
    public RadarPlanSnapshot Plan { get; private set; }

    /// <summary>当前单帧求解统计信息。</summary>
    public RadarSolveStats Stats { get; private set; }

    /// <summary>重置快照全部逻辑计数与标量字段，不释放预分配数组（0 B 堆分配）。</summary>
    public void Clear()
    {
        FrameTimestampMs = 0;
        NowSec = 0f;
        AreaKind = RadarAreaKind.None;
        Arena = ArenaBounds.CreateUnbounded();
        HasCorridorPatch = false;
        CorridorOriginMin = Vector2.Zero;
        CorridorCellSizeYalms = RollingWalkablePatch.CellSizeYalms;
        HazardCount = 0;
        PathPointCount = 0;
        AllyCount = 0;
        TetherLinkCount = 0;
        StageWaypointCount = 0;
        LandmarkCount = 0;
        EncounterModuleKey = null;
        EncounterPhaseId = null;
        EncounterStateName = null;
        FlowNodeId = null;
        Boss = default;
        SelfPosition = Vector2.Zero;
        SelfPositionY = 0f;
        SelfFacingRadians = 0f;
        CameraAzimuthRadians = 0f;
        Plan = default;
        Stats = default;
    }

    /// <summary>设置帧单调时间戳与求解基准秒数。</summary>
    public void SetTiming(long frameTimestampMs, float nowSec)
    {
        FrameTimestampMs = frameTimestampMs;
        NowSec = nowSec;
    }

    /// <summary>设置 Boss 精确场地边界并切换为 <see cref="RadarAreaKind.BossArena"/>。</summary>
    public void SetBossArena(in ArenaBounds arena)
    {
        Arena = arena;
        HasCorridorPatch = false;
        AreaKind = arena.IsUnbounded ? RadarAreaKind.None : RadarAreaKind.BossArena;
    }

    /// <summary>将走廊滚动可行走位图零分配复制到快照副本并切换为 <see cref="RadarAreaKind.CorridorPatch"/>。</summary>
    public void CopyCorridorPatch(RollingWalkablePatch patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        Arena = ArenaBounds.CreateUnbounded();
        HasCorridorPatch = patch.HasAnchor;
        CorridorOriginMin = patch.OriginMin;
        CorridorCellSizeYalms = RollingWalkablePatch.CellSizeYalms;
        if (patch.HasAnchor)
        {
            patch.Cells.CopyTo(_corridorCells);
            AreaKind = RadarAreaKind.CorridorPatch;
        }
        else
        {
            Array.Fill(_corridorCells, WalkableCellState.Unknown);
            AreaKind = RadarAreaKind.None;
        }
    }

    /// <summary>根据 <see cref="WalkableDomain"/> 自动设置 Boss 场地或复制走廊可行走位图（0 B 堆分配）。</summary>
    public void SetWalkableDomain(in WalkableDomain domain)
    {
        if (!domain.Arena.IsUnbounded)
        {
            var arena = domain.Arena;
            SetBossArena(in arena);
            return;
        }

        if (domain.CorridorPatch is { } patch)
        {
            CopyCorridorPatch(patch);
            return;
        }

        Arena = ArenaBounds.CreateUnbounded();
        HasCorridorPatch = false;
        AreaKind = RadarAreaKind.None;
    }

    /// <summary>设置玩家自身空间姿态与相机方位角。</summary>
    public void SetSelf(Vector2 positionXZ, float positionY, float facingRadians, float cameraAzimuthRadians = 0f)
    {
        SelfPosition = positionXZ;
        SelfPositionY = positionY;
        SelfFacingRadians = facingRadians;
        CameraAzimuthRadians = cameraAzimuthRadians;
    }

    /// <summary>设置当前主目标 Boss 快照。</summary>
    public void SetBoss(in RadarBossEntry boss) => Boss = boss;

    /// <summary>设置规划意图与路径折线点集（自动截断至 <see cref="MaxPathPoints"/>，0 B 堆分配）。</summary>
    public void SetPlan(in RadarPlanSnapshot plan, ReadOnlySpan<Vector2> pathPoints)
    {
        Plan = plan;
        var count = Math.Min(pathPoints.Length, MaxPathPoints);
        for (var i = 0; i < count; i++)
            _pathPoints[i] = pathPoints[i];
        PathPointCount = count;
    }

    /// <summary>从 <see cref="SolverResult"/> 与工作区航点零分配填充规划意图与路径折线。</summary>
    public void SetPlanFromSolver(
        in SolverResult result,
        ReadOnlySpan<Vector2> waypoints,
        float groundY,
        RadarPositionalSector desiredPositional = RadarPositionalSector.None,
        bool isUrgentEvade = false,
        Vector2? overrideSlidecastDir = null)
    {
        var slidecast = overrideSlidecastDir ?? result.PreferredSlidecastDir;
        var plan = new RadarPlanSnapshot
        {
            NeedsMove = result.NeedsMove,
            HasTargetPoint = result.Tier != SolveTier.None,
            TargetPoint = result.TargetPoint,
            TargetPointY = groundY,
            IsUrgentEvade = isUrgentEvade || result.MustInterruptCast || (result.NeedsMove && result.TimeUntilMandatoryMoveSec <= 1.0f),
            HasSippWait = result.HasSippWait,
            SippWaitPoint = result.WaitPoint,
            SippWaitDurationSec = result.WaitDurationSec,
            SlidecastDirection = slidecast,
            DesiredPositional = desiredPositional,
            TimeUntilMandatoryMoveSec = result.TimeUntilMandatoryMoveSec
        };
        SetPlan(in plan, waypoints);
    }

    /// <summary>设置求解统计信息。</summary>
    public void SetStats(in RadarSolveStats stats) => Stats = stats;

    /// <summary>从 <see cref="SolverResult"/> 与当前小队模式填充求解统计。</summary>
    public void SetStatsFromSolver(in SolverResult result, PartyPlayMode partyMode)
    {
        Stats = new RadarSolveStats
        {
            Tier = result.Tier,
            ElapsedMicroseconds = result.ElapsedMicroseconds,
            PartyMode = partyMode,
            EvaluatedCandidates = result.EvaluatedCandidates,
            ExpandedSippNodes = result.ExpandedSippNodes,
            NarrowGapRetries = result.NarrowGapRetries
        };
    }

    /// <summary>向快照追加单条活跃危险原语；达到容量上限 <see cref="MaxHazards"/> 时返回 false。</summary>
    public bool TryAddHazard(in RadarHazardEntry entry)
    {
        if (HazardCount >= MaxHazards)
            return false;

        _hazards[HazardCount++] = entry;
        return true;
    }

    /// <summary>从求解器危险原语与协同三态视觉输出零分配批量填充活跃危险列表。</summary>
    public void CopyHazards(
        ReadOnlySpan<HazardPrimitive> primitives,
        float nowSec,
        ReadOnlySpan<CooperativeHazardVisual> coopVisuals = default)
    {
        HazardCount = 0;
        for (var i = 0; i < primitives.Length && HazardCount < MaxHazards; i++)
        {
            ref readonly var primitive = ref primitives[i];
            if (primitive.EndSec <= nowSec || primitive.DangerWeight <= 0f)
                continue;

            var coopState = RadarCoopState.None;
            var timeUntilSrd = float.PositiveInfinity;
            var unavoidable = false;
            string? hintKey = null;

            if (TryFindCoopVisual(in primitive, coopVisuals, out var visual))
            {
                coopState = RadarHazardEntry.MapCoopState(visual.State);
                timeUntilSrd = visual.TimeUntilSrdSec;
                unavoidable = visual.UnavoidableByWalking;
                hintKey = coopState switch
                {
                    RadarCoopState.TrustOwner => TrustRadarLocKeys.CoopTrustOwner,
                    RadarCoopState.AlertPrepare => unavoidable
                        ? TrustRadarLocKeys.StatusUnavoidable
                        : TrustRadarLocKeys.CoopAlertPrepare,
                    RadarCoopState.FallbackEvade => TrustRadarLocKeys.CoopFallbackEvade,
                    _ => null
                };
            }

            _hazards[HazardCount++] = RadarHazardEntry.FromPrimitive(
                in primitive,
                nowSec,
                coopState,
                timeUntilSrd,
                unavoidable,
                hintKey);
        }
    }

    /// <summary>向快照追加单名队友实体；达到容量上限 <see cref="MaxAllies"/> 时返回 false。</summary>
    public bool TryAddAlly(in RadarAllyEntry entry)
    {
        if (AllyCount >= MaxAllies)
            return false;

        _allies[AllyCount++] = entry;
        return true;
    }

    /// <summary>从协同层小队快照、机制三态输出与可选 Layer 2 槽位分配结果零分配批量填充队友列表。</summary>
    public void CopyAllies(
        ReadOnlySpan<AllySnapshot> allies,
        ReadOnlySpan<CooperativeHazardVisual> coopVisuals = default,
        ReadOnlySpan<TacticalSlotAssignment> slotAssignments = default)
    {
        AllyCount = 0;
        for (var i = 0; i < allies.Length && AllyCount < MaxAllies; i++)
        {
            ref readonly var ally = ref allies[i];
            var isOwner = IsEntityMechanicOwner(ally.EntityId, coopVisuals);
            var hasSlot = TryFindSlotAssignment(ally.EntityId, slotAssignments, out var assignedSlot);
            _allies[AllyCount++] = new RadarAllyEntry
            {
                EntityId = ally.EntityId,
                Position = ally.Position,
                FacingRadians = ally.FacingRadians,
                Role = ally.Role,
                IsNpcBuddy = ally.IsNpcBuddy,
                IsMechanicOwner = isOwner,
                IsCasting = ally.IsCasting,
                IsIncapacitated = (ally.StatusFlags & AllyStatusFlags.Incapacitated) != 0,
                AssignedSlot = hasSlot ? assignedSlot.AssignedSlot : PartyPosition.None,
                HasAssignedAnchor = hasSlot,
                AssignedAnchorXZ = hasSlot ? assignedSlot.AssignedAnchorXZ : Vector2.Zero
            };
        }
    }

    /// <summary>向快照追加单条动态耦合连线；达到容量上限 <see cref="MaxTetherLinks"/> 时返回 false。</summary>
    public bool TryAddTetherLink(in RadarTetherLink link)
    {
        if (TetherLinkCount >= MaxTetherLinks)
            return false;

        _tetherLinks[TetherLinkCount++] = link;
        return true;
    }

    /// <summary>零分配批量复制动态耦合连线列表（自动截断至 <see cref="MaxTetherLinks"/>）。</summary>
    public void CopyTetherLinks(ReadOnlySpan<RadarTetherLink> links)
    {
        var count = Math.Min(links.Length, MaxTetherLinks);
        for (var i = 0; i < count; i++)
            _tetherLinks[i] = links[i];
        TetherLinkCount = count;
    }

    /// <summary>向快照追加单个多阶段路径编号航点；达到容量上限 <see cref="MaxStageWaypoints"/> 时返回 false。</summary>
    public bool TryAddStageWaypoint(in RadarStageWaypoint waypoint)
    {
        if (StageWaypointCount >= MaxStageWaypoints)
            return false;

        _stageWaypoints[StageWaypointCount++] = waypoint;
        return true;
    }

    /// <summary>零分配批量复制多阶段路径编号航点（自动截断至 <see cref="MaxStageWaypoints"/>）。</summary>
    public void CopyStageWaypoints(ReadOnlySpan<RadarStageWaypoint> waypoints)
    {
        var count = Math.Min(waypoints.Length, MaxStageWaypoints);
        for (var i = 0; i < count; i++)
            _stageWaypoints[i] = waypoints[i];
        StageWaypointCount = count;
    }

    /// <summary>由 <see cref="CommittedTrajectoryPlan"/> 阶段锚点零分配填充多阶段路径编号航点。</summary>
    public void CopyStageWaypointsFromAnchors(
        ReadOnlySpan<TacticalStageAnchor> anchors,
        bool hasReturnAnchor = false,
        Vector2 returnAnchorXZ = default)
    {
        var count = Math.Min(anchors.Length, MaxStageWaypoints);
        for (var i = 0; i < count; i++)
        {
            ref readonly var a = ref anchors[i];
            var isReturn = hasReturnAnchor && Vector2.DistanceSquared(a.PositionXZ, returnAnchorXZ) <= 0.36f;
            _stageWaypoints[i] = new RadarStageWaypoint
            {
                Position = a.PositionXZ,
                StageIndex = a.StageIndex,
                ArriveAtSec = a.ArriveAtSec,
                DwellSec = a.DwellSec,
                ActionFlags = a.ActionFlags,
                IsReturnAnchor = isReturn,
                HasFacingLock = a.HasFacingLock,
                LockedFacingRad = a.LockedFacingRad
            };
        }

        StageWaypointCount = count;
    }

    /// <summary>向快照追加单条持久空间地标；达到容量上限 <see cref="MaxLandmarks"/> 时返回 false。</summary>
    public bool TryAddLandmark(in RadarLandmarkEntry landmark)
    {
        if (LandmarkCount >= MaxLandmarks)
            return false;

        _landmarks[LandmarkCount++] = landmark;
        return true;
    }

    /// <summary>零分配批量复制持久空间地标列表（自动截断至 <see cref="MaxLandmarks"/>）。</summary>
    public void CopyLandmarks(ReadOnlySpan<RadarLandmarkEntry> landmarks)
    {
        var count = Math.Min(landmarks.Length, MaxLandmarks);
        for (var i = 0; i < count; i++)
            _landmarks[i] = landmarks[i];
        LandmarkCount = count;
    }

    /// <summary>设置当前机制模块阶段、状态名与流程节点轻量遥测标识（引用赋值，0 B 堆分配）。</summary>
    public void SetEncounterTelemetry(
        string? moduleKey,
        string? phaseId,
        string? stateName,
        string? flowNodeId)
    {
        EncounterModuleKey = moduleKey;
        EncounterPhaseId = phaseId;
        EncounterStateName = stateName;
        FlowNodeId = flowNodeId;
    }

    private static bool TryFindSlotAssignment(
        ulong entityId,
        ReadOnlySpan<TacticalSlotAssignment> assignments,
        out TacticalSlotAssignment matched)
    {
        if (entityId != 0)
        {
            for (var i = 0; i < assignments.Length; i++)
            {
                if (assignments[i].EntityId == entityId)
                {
                    matched = assignments[i];
                    return true;
                }
            }
        }

        matched = default;
        return false;
    }

    private static bool TryFindCoopVisual(
        in HazardPrimitive primitive,
        ReadOnlySpan<CooperativeHazardVisual> visuals,
        out CooperativeHazardVisual matched)
    {
        for (var i = 0; i < visuals.Length; i++)
        {
            ref readonly var v = ref visuals[i];
            if ((primitive.Id != 0 && v.HazardId == primitive.Id)
                || (primitive.Id == 0 && primitive.OwnerEntityId != 0 && v.OwnerEntityId == primitive.OwnerEntityId))
            {
                matched = v;
                return true;
            }
        }

        matched = default;
        return false;
    }

    private static bool IsEntityMechanicOwner(ulong entityId, ReadOnlySpan<CooperativeHazardVisual> visuals)
    {
        if (entityId == 0)
            return false;

        for (var i = 0; i < visuals.Length; i++)
        {
            if (visuals[i].OwnerEntityId == entityId)
                return true;
        }

        return false;
    }
}

/// <summary>
/// 单线程零分配双缓冲雷达快照容器：写入端通过 <see cref="BeginWrite"/> 就地填充后台槽，
/// 完成后调用 <see cref="CommitWrite"/> 切换读指针，保证渲染器始终读到完整一致的单帧快照。
/// </summary>
public sealed class RadarSnapshotDoubleBuffer
{
    private readonly RadarRenderSnapshot[] _slots = [new(), new()];
    private int _readIndex;
    private bool _hasSnapshot;

    /// <summary>是否已提交至少一帧有效可读快照。</summary>
    public bool HasSnapshot => _hasSnapshot;

    /// <summary>获取可写入的后台槽并清空旧内容（0 B 堆分配）。</summary>
    public RadarRenderSnapshot BeginWrite()
    {
        var writeSlot = _slots[1 - _readIndex];
        writeSlot.Clear();
        return writeSlot;
    }

    /// <summary>将刚填充完毕的后台槽原子切换为最新可读快照。</summary>
    public void CommitWrite()
    {
        _readIndex = 1 - _readIndex;
        _hasSnapshot = true;
    }

    /// <summary>尝试获取最新已提交的完整可读快照。</summary>
    public bool TryGetReadable(out RadarRenderSnapshot snapshot)
    {
        if (!_hasSnapshot)
        {
            snapshot = null!;
            return false;
        }

        snapshot = _slots[_readIndex];
        return true;
    }

    /// <summary>重置双缓冲为无快照空态（不释放预分配内存）。</summary>
    public void Reset()
    {
        _hasSnapshot = false;
        _slots[0].Clear();
        _slots[1].Clear();
    }
}

/// <summary>
/// 2D 战术雷达状态源接口：解耦渲染层与真实配置/运行时求解管线，便于 Wave 2B 注入与离线无头测试。
/// </summary>
public interface ITrustRadarStateSource
{
    /// <summary>2D 战术雷达窗口当前是否开启可见。</summary>
    bool IsRadarVisible { get; }

    /// <summary>是否启用克制的 3D 世界贴地投影（仅最终目标落点与紧急撤离指引线）。</summary>
    bool Is3DProjectionEnabled { get; }

    /// <summary>雷达画布朝向模式（北朝上 / 随相机朝上）。</summary>
    RadarOrientationMode OrientationMode { get; }

    /// <summary>雷达画布手动缩放倍率。</summary>
    float ZoomScale { get; }

    /// <summary>尝试获取当前帧只读渲染快照；无有效数据时返回 false。</summary>
    bool TryGetSnapshot(out RadarRenderSnapshot snapshot);
}

/// <summary>
/// 2D 战术雷达默认空态状态源（在 Wave 2B 真实运行时接入前作为 DI 安全兜底，零开销且不抛异常）。
/// </summary>
public sealed class NullTrustRadarStateSource : ITrustRadarStateSource
{
    /// <summary>共享无状态单例。</summary>
    public static readonly NullTrustRadarStateSource Instance = new();

    private NullTrustRadarStateSource() { }

    /// <inheritdoc />
    public bool IsRadarVisible => false;

    /// <inheritdoc />
    public bool Is3DProjectionEnabled => false;

    /// <inheritdoc />
    public RadarOrientationMode OrientationMode => RadarOrientationMode.NorthUp;

    /// <inheritdoc />
    public float ZoomScale => 1f;

    /// <inheritdoc />
    public bool TryGetSnapshot(out RadarRenderSnapshot snapshot)
    {
        snapshot = null!;
        return false;
    }
}

/// <summary>
/// 2D 战术雷达界面使用的本地化键常量清单（集中声明供 Wave 2B 在 <c>Config/loc/{zh-cn,en}.json</c> 补齐词条）。
/// </summary>
public static class TrustRadarLocKeys
{
    /// <summary>雷达浮窗标题。</summary>
    public const string WindowTitle = "trust.radar.window.title";

    /// <summary>亲信/剧情辅助 NPC 模式标签。</summary>
    public const string ModeNpc = "trust.radar.mode.npc";

    /// <summary>真人/高难小队模式标签。</summary>
    public const string ModeParty = "trust.radar.mode.party";

    /// <summary>北朝上朝向标签。</summary>
    public const string OrientationNorth = "trust.radar.orientation.north";

    /// <summary>随视角朝向标签。</summary>
    public const string OrientationCamera = "trust.radar.orientation.camera";

    /// <summary>Boss 场地地形标签。</summary>
    public const string AreaBossArena = "trust.radar.area.arena";

    /// <summary>走廊局部地形标签。</summary>
    public const string AreaCorridor = "trust.radar.area.corridor";

    /// <summary>协同三态：信任队友引导。</summary>
    public const string CoopTrustOwner = "trust.radar.coop.trust_owner";

    /// <summary>协同三态：预备滑步。</summary>
    public const string CoopAlertPrepare = "trust.radar.coop.alert_prepare";

    /// <summary>协同三态：紧急兜底撤离。</summary>
    public const string CoopFallbackEvade = "trust.radar.coop.fallback_evade";

    /// <summary>SIPP 原地等待穿行提示。</summary>
    public const string StatusSippWait = "trust.radar.status.sipp_wait";

    /// <summary>不可步行逃脱提示。</summary>
    public const string StatusUnavoidable = "trust.radar.status.unavoidable";

    /// <summary>最终安全落点提示。</summary>
    public const string LegendSafeTarget = "trust.radar.legend.target";

    /// <summary>冲刺状态：就绪。</summary>
    public const string SprintReady = "trust.radar.sprint.ready";

    /// <summary>冲刺状态：激活中。</summary>
    public const string SprintActive = "trust.radar.sprint.active";

    /// <summary>冲刺状态：已为 63s 时间轴硬机制预留。</summary>
    public const string SprintReserved = "trust.radar.sprint.reserved";

    /// <summary>冲刺状态：冷却中。</summary>
    public const string SprintCooldown = "trust.radar.sprint.cooldown";

    /// <summary>主线程同步护栏接管标识。</summary>
    public const string GuardActive = "trust.radar.guard.active";
}
