using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust;

/// <summary>
/// Layer 1 因果剧本图中的有向边类别。
/// </summary>
public enum ChoreographyEdgeKind : byte
{
    /// <summary>阶段顺序因果前向边（<c>S_k → S_{k+1}</c>）。</summary>
    CausalForward = 0,

    /// <summary>Debuff 多轮传染链边（前轮传染状态机驱动后轮阶段）。</summary>
    ContagionChain = 1,

    /// <summary>回返时空锚点反向交集边（<c>S_return → S_place</c>，要求放置区与回返安全集求交）。</summary>
    BackwardReturnIntersection = 2,

    /// <summary>未揭晓条件分支边（如左右刀未明前同时展开多分支等待揭晓剪枝）。</summary>
    ConditionalBranch = 3
}

/// <summary>
/// Layer 1 因果剧本图中的单条有向边（值类型，零分配）。
/// </summary>
public readonly struct ChoreographyStageEdge
{
    /// <summary>起点阶段序号（0..7）。</summary>
    public byte FromStage { get; init; }

    /// <summary>终点阶段序号（0..7）。</summary>
    public byte ToStage { get; init; }

    /// <summary>边语义类别。</summary>
    public ChoreographyEdgeKind Kind { get; init; }

    /// <summary>关联规则 ID。</summary>
    public uint SourceRuleId { get; init; }

    /// <summary>关联条件分支标识（0 = 公共边，1..3 = 特定分支边）。</summary>
    public byte BranchId { get; init; }
}

/// <summary>
/// 剧本图展开后的单条危险原语记录（携带阶段、分支、穿尾实测解封与来源元数据，纯值类型）。
/// </summary>
public readonly struct ExpandedChoreographyPrimitive
{
    /// <summary>来源规则 ID。</summary>
    public uint SourceRuleId { get; init; }

    /// <summary>所属阶段序号（0..7）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>所属条件分支标识（0 = 公共必发，1..3 = 特定分支）。</summary>
    public byte BranchId { get; init; }

    /// <summary>几何与时间危险原语。</summary>
    public HazardPrimitive Hazard { get; init; }

    /// <summary>是否由分身延迟回放投影生成。</summary>
    public bool IsFromCloneProjection { get; init; }

    /// <summary>是否由友方水晶 Minkowski 避让约束生成。</summary>
    public bool IsFriendlyExclusion { get; init; }

    /// <summary>是否属于多波穿尾序列。</summary>
    public bool IsTrailingWave { get; init; }

    /// <summary>穿尾或 Debuff 波次序号（0 基）。</summary>
    public byte WaveIndex { get; init; }

    /// <summary>是否已获得实测 <c>ActionEffect</c> 即时解封确认（穿尾反向延迟裕度归零）。</summary>
    public bool IsReleasedByActionEffect { get; init; }

    /// <summary>该原语可安全踏入的解封时刻（秒；已由 ActionEffect 确认时等于实测结算时刻）。</summary>
    public float SafeReentryAtSec { get; init; }
}

/// <summary>
/// 剧本图展开后的单阶段节点摘要（值类型）。
/// </summary>
public readonly struct ChoreographyStageNode
{
    /// <summary>阶段序号（0..7）。</summary>
    public byte StageIndex { get; init; }

    /// <summary>该阶段是否处于激活状态。</summary>
    public bool IsActive { get; init; }

    /// <summary>阶段最早活跃起始时刻（秒）。</summary>
    public float StartSec { get; init; }

    /// <summary>阶段最终结算时刻（秒）。</summary>
    public float ResolveSec { get; init; }

    /// <summary>该阶段是否包含槽位组合匹配规则。</summary>
    public bool HasSlotRule { get; init; }

    /// <summary>该阶段对应的槽位规则索引（指向 <see cref="ChoreographyGraph.SlotRules"/>，无则为 -1）。</summary>
    public sbyte SlotRuleIndex { get; init; }

    /// <summary>该阶段是否被回返反向交集边指向（放置阶段需与回返阶段安全集求交）。</summary>
    public bool HasBackwardReturnIntersection { get; init; }

    /// <summary>指向本阶段的回返结算阶段序号（无则为 255）。</summary>
    public byte LinkedReturnStageIndex { get; init; }

    /// <summary>该阶段展开出的危险原语数量。</summary>
    public int PrimitiveCount { get; init; }
}

/// <summary>
/// 展开后的 <c>Player ↔ Clone</c> 实体绑定快照（值类型）。
/// </summary>
public readonly struct CloneBindingEntry
{
    /// <summary>真实玩家实体 ID。</summary>
    public ulong PlayerEntityId { get; init; }

    /// <summary>对应分身实体 ID。</summary>
    public ulong CloneEntityId { get; init; }

    /// <summary>分身映射出的玩家搭档实体 ID（无连线搭档时为 0）。</summary>
    public ulong MappedPartnerPlayerId { get; init; }

    /// <summary>真实结算时刻（秒）。</summary>
    public float ReplayAtSec { get; init; }

    /// <summary>投影后的世界锚点坐标（X, Z）。</summary>
    public Vector2 ProjectedAnchorXZ { get; init; }

    /// <summary>投影后的朝向弧度。</summary>
    public float ProjectedFacingRad { get; init; }

    /// <summary>投影机制类别。</summary>
    public CloneProjectedMechanicKind ProjectedKind { get; init; }

    /// <summary>目标阶段序号。</summary>
    public byte StageIndex { get; init; }
}

/// <summary>
/// 展开后的回返时空锚点与定身前锁向节点（值类型）。
/// </summary>
public readonly struct ExpandedTemporalAnchor
{
    /// <summary>来源规则 ID。</summary>
    public uint SourceRuleId { get; init; }

    /// <summary>归属玩家实体 ID。</summary>
    public ulong OwnerEntityId { get; init; }

    /// <summary>放置阶段序号。</summary>
    public byte PlacementStageIndex { get; init; }

    /// <summary>回返阶段序号。</summary>
    public byte ReturnStageIndex { get; init; }

    /// <summary>所属分支标识。</summary>
    public byte BranchId { get; init; }

    /// <summary>记录坐标时刻（秒）。</summary>
    public float PlaceAtSec { get; init; }

    /// <summary>眩晕定身时刻（秒）。</summary>
    public float StunAtSec { get; init; }

    /// <summary>回返生效时刻（秒）。</summary>
    public float ReturnAtSec { get; init; }

    /// <summary>基于 150ms 延迟预算提前触发定身锁向的起始时刻（秒）。</summary>
    public float FacingPreLockStartSec { get; init; }

    /// <summary>是否已真实记录回返坐标。</summary>
    public bool HasRecordedAnchor { get; init; }

    /// <summary>有效回返锚点世界坐标（已记录取实测值，未记录取模板/规划坐标）。</summary>
    public Vector2 EffectiveAnchorXZ { get; init; }

    /// <summary>锚点容差半径（yalms）。</summary>
    public float ToleranceYalms { get; init; }

    /// <summary>是否要求定身前锁定朝向。</summary>
    public bool RequiresPreStunFacingLock { get; init; }

    /// <summary>解析完成的目标锁定朝向（弧度）。</summary>
    public float ResolvedLockedFacingRad { get; init; }

    /// <summary>对应的凝视禁止弧（若配置了背对凝视源）。</summary>
    public ForbiddenFacingArc GazeForbiddenArc { get; init; }

    /// <summary>是否存在需要遵守的凝视禁止弧。</summary>
    public bool HasGazeForbiddenArc { get; init; }
}

/// <summary>
/// 展开后的运动学覆写与提前截断/锁向时窗（值类型）。
/// </summary>
public readonly struct ExpandedKinematicsOverride
{
    /// <summary>原始覆写规约。</summary>
    public KinematicsOverrideSpec Spec { get; init; }

    /// <summary>计入 150ms 延迟预算后的提前生效时刻（静止提前截断 / 凝视提前锁向，秒）。</summary>
    public float EffectiveLeadStartSec { get; init; }

    /// <summary>静止/热病解禁兜底时刻（秒；须配合实测移除事件联合判定）。</summary>
    public float FallbackReleaseSec { get; init; }
}

/// <summary>
/// 预分配固定容量的 8 类原语提交缓冲（实现 <see cref="ITrustChoreographySink"/>，热路径严格 0 B 堆分配）。
/// </summary>
public sealed class ChoreographySubmissionBuffer : ITrustChoreographySink
{
    /// <summary>最大槽位规则提交容量。</summary>
    public const int MaxSlotRules = 8;

    /// <summary>最大分身投影规则提交容量。</summary>
    public const int MaxCloneRules = 16;

    /// <summary>最大 Debuff 波次展开规则提交容量。</summary>
    public const int MaxDebuffRules = 32;

    /// <summary>最大耦合约束提交容量。</summary>
    public const int MaxCoupledConstraints = 16;

    /// <summary>最大回返锚点约束提交容量。</summary>
    public const int MaxTemporalAnchors = 8;

    /// <summary>最大穿尾序列提交容量。</summary>
    public const int MaxTrailingWaves = 16;

    /// <summary>最大运动学覆写提交容量。</summary>
    public const int MaxKinematicsOverrides = 16;

    /// <summary>最大疾跑窗口声明提交容量。</summary>
    public const int MaxSprintWindows = 16;

    /// <summary>预分配槽位规则数组。</summary>
    public readonly SlotAssignmentRule[] SlotRules = new SlotAssignmentRule[MaxSlotRules];

    /// <summary>有效槽位规则计数。</summary>
    public int SlotRuleCount;

    /// <summary>预分配分身投影规则数组。</summary>
    public readonly CloneProjectionRule[] CloneRules = new CloneProjectionRule[MaxCloneRules];

    /// <summary>有效分身投影规则计数。</summary>
    public int CloneRuleCount;

    /// <summary>预分配 Debuff 展开规则数组。</summary>
    public readonly DebuffWaveExpander[] DebuffRules = new DebuffWaveExpander[MaxDebuffRules];

    /// <summary>有效 Debuff 展开规则计数。</summary>
    public int DebuffRuleCount;

    /// <summary>预分配耦合约束数组。</summary>
    public readonly CoupledBandConstraint[] CoupledConstraints = new CoupledBandConstraint[MaxCoupledConstraints];

    /// <summary>有效耦合约束计数。</summary>
    public int CoupledConstraintCount;

    /// <summary>预分配回返锚点约束数组。</summary>
    public readonly TemporalAnchorConstraint[] TemporalAnchors = new TemporalAnchorConstraint[MaxTemporalAnchors];

    /// <summary>有效回返锚点约束计数。</summary>
    public int TemporalAnchorCount;

    /// <summary>预分配穿尾序列数组。</summary>
    public readonly TrailingWaveSpec[] TrailingWaves = new TrailingWaveSpec[MaxTrailingWaves];

    /// <summary>有效穿尾序列计数。</summary>
    public int TrailingWaveCount;

    /// <summary>预分配运动学覆写数组。</summary>
    public readonly KinematicsOverrideSpec[] KinematicsOverrides = new KinematicsOverrideSpec[MaxKinematicsOverrides];

    /// <summary>有效运动学覆写计数。</summary>
    public int KinematicsOverrideCount;

    /// <summary>预分配疾跑窗口声明数组。</summary>
    public readonly SprintWindowDeclaration[] SprintWindows = new SprintWindowDeclaration[MaxSprintWindows];

    /// <summary>有效疾跑窗口声明计数。</summary>
    public int SprintWindowCount;

    /// <summary>当前活跃分支位掩码（bit k 对应 BranchId k；0 表示自动启用全部已申报分支）。</summary>
    public byte ActiveBranchMask;

    /// <summary>已揭晓的唯一分支标识（0 = 未揭晓保持多分支并存，1..3 = 已揭晓剪枝其他分支）。</summary>
    public byte ResolvedBranchId;

    /// <inheritdoc />
    public void Clear()
    {
        SlotRuleCount = 0;
        CloneRuleCount = 0;
        DebuffRuleCount = 0;
        CoupledConstraintCount = 0;
        TemporalAnchorCount = 0;
        TrailingWaveCount = 0;
        KinematicsOverrideCount = 0;
        SprintWindowCount = 0;
        ActiveBranchMask = 0;
        ResolvedBranchId = 0;
    }

    /// <inheritdoc />
    public bool SubmitSlotAssignment(in SlotAssignmentRule rule)
    {
        if (SlotRuleCount >= MaxSlotRules)
            return false;

        SlotRules[SlotRuleCount++] = rule;
        return true;
    }

    /// <inheritdoc />
    public bool SubmitCloneProjection(in CloneProjectionRule rule)
    {
        if (CloneRuleCount >= MaxCloneRules)
            return false;

        CloneRules[CloneRuleCount++] = rule;
        return true;
    }

    /// <inheritdoc />
    public bool SubmitDebuffWave(in DebuffWaveExpander rule)
    {
        if (DebuffRuleCount >= MaxDebuffRules)
            return false;

        DebuffRules[DebuffRuleCount++] = rule;
        return true;
    }

    /// <inheritdoc />
    public bool SubmitCoupledBand(in CoupledBandConstraint constraint)
    {
        if (CoupledConstraintCount >= MaxCoupledConstraints)
            return false;

        CoupledConstraints[CoupledConstraintCount++] = constraint;
        return true;
    }

    /// <inheritdoc />
    public bool SubmitTemporalAnchor(in TemporalAnchorConstraint constraint)
    {
        if (TemporalAnchorCount >= MaxTemporalAnchors)
            return false;

        TemporalAnchors[TemporalAnchorCount++] = constraint;
        return true;
    }

    /// <inheritdoc />
    public bool SubmitTrailingWave(in TrailingWaveSpec spec)
    {
        if (TrailingWaveCount >= MaxTrailingWaves)
            return false;

        TrailingWaves[TrailingWaveCount++] = spec;
        return true;
    }

    /// <inheritdoc />
    public bool SubmitKinematicsOverride(in KinematicsOverrideSpec spec)
    {
        if (KinematicsOverrideCount >= MaxKinematicsOverrides)
            return false;

        KinematicsOverrides[KinematicsOverrideCount++] = spec;
        return true;
    }

    /// <inheritdoc />
    public bool SubmitSprintWindow(in SprintWindowDeclaration declaration)
    {
        if (SprintWindowCount >= MaxSprintWindows)
            return false;

        SprintWindows[SprintWindowCount++] = declaration;
        return true;
    }

    /// <inheritdoc />
    public void SetBranchState(byte activeBranchMask, byte resolvedBranchId = 0)
    {
        ActiveBranchMask = activeBranchMask;
        ResolvedBranchId = resolvedBranchId;
    }

    /// <inheritdoc />
    public bool ConfirmTrailingWaveActionEffect(uint ruleId, byte waveIndex, float confirmedAtSec)
    {
        var updated = false;
        for (var i = 0; i < TrailingWaveCount; i++)
        {
            if (TrailingWaves[i].RuleId == ruleId)
            {
                TrailingWaves[i] = TrailingWaves[i].WithActionEffectConfirmed(waveIndex, confirmedAtSec);
                updated = true;
            }
        }

        return updated;
    }
}

/// <summary>
/// 固定预分配容量的 Layer 1 多阶段因果剧本图（最多 8 阶段 / 128 原语 / 16 耦合约束 / 8 槽位，热路径 0 B GC）。
/// </summary>
public sealed class ChoreographyGraph
{
    /// <summary>最大阶段数。</summary>
    public const int MaxStages = 8;

    /// <summary>最大展开危险原语总数。</summary>
    public const int MaxPrimitives = 128;

    /// <summary>最大耦合约束总数。</summary>
    public const int MaxCoupledConstraints = 16;

    /// <summary>单阶段最大槽位数（标准 8 人小队）。</summary>
    public const int MaxSlots = 8;

    /// <summary>最大有向边数（含前向、传染、反向回返交集与条件分支边）。</summary>
    public const int MaxEdges = 48;

    /// <summary>最大分身实体映射数。</summary>
    public const int MaxCloneBindings = 16;

    /// <summary>最大回返锚点节点数。</summary>
    public const int MaxTemporalAnchors = 8;

    /// <summary>最大展开运动学覆写数。</summary>
    public const int MaxKinematicsOverrides = 24;

    /// <summary>最大展开疾跑窗口数。</summary>
    public const int MaxSprintWindows = 16;

    /// <summary>预分配阶段节点数组。</summary>
    public readonly ChoreographyStageNode[] Stages = new ChoreographyStageNode[MaxStages];

    /// <summary>当前激活的阶段数量（0..8）。</summary>
    public int ActiveStageCount;

    /// <summary>预分配有向边数组。</summary>
    public readonly ChoreographyStageEdge[] Edges = new ChoreographyStageEdge[MaxEdges];

    /// <summary>当前有向边数量。</summary>
    public int EdgeCount;

    /// <summary>预分配展开危险原语数组（上限 128）。</summary>
    public readonly ExpandedChoreographyPrimitive[] Primitives = new ExpandedChoreographyPrimitive[MaxPrimitives];

    /// <summary>当前展开危险原语总数。</summary>
    public int PrimitiveCount;

    /// <summary>预分配耦合约束数组（上限 16）。</summary>
    public readonly CoupledBandConstraint[] CoupledConstraints = new CoupledBandConstraint[MaxCoupledConstraints];

    /// <summary>当前耦合约束数量。</summary>
    public int CoupledConstraintCount;

    /// <summary>预分配经过流派旋转变换后的各阶段槽位规则（上限 8）。</summary>
    public readonly SlotAssignmentRule[] SlotRules = new SlotAssignmentRule[MaxStages];

    /// <summary>当前槽位规则数量。</summary>
    public int SlotRuleCount;

    /// <summary>预分配分身实体绑定数组。</summary>
    public readonly CloneBindingEntry[] CloneBindings = new CloneBindingEntry[MaxCloneBindings];

    /// <summary>当前分身实体绑定数量。</summary>
    public int CloneBindingCount;

    /// <summary>预分配回返锚点展开数组。</summary>
    public readonly ExpandedTemporalAnchor[] TemporalAnchors = new ExpandedTemporalAnchor[MaxTemporalAnchors];

    /// <summary>当前回返锚点数量。</summary>
    public int TemporalAnchorCount;

    /// <summary>预分配运动学覆写展开数组。</summary>
    public readonly ExpandedKinematicsOverride[] KinematicsOverrides = new ExpandedKinematicsOverride[MaxKinematicsOverrides];

    /// <summary>当前运动学覆写数量。</summary>
    public int KinematicsOverrideCount;

    /// <summary>预分配疾跑窗口数组。</summary>
    public readonly SprintWindowDeclaration[] SprintWindows = new SprintWindowDeclaration[MaxSprintWindows];

    /// <summary>当前疾跑窗口数量。</summary>
    public int SprintWindowCount;

    /// <summary>当前有效条件分支位掩码。</summary>
    public byte ActiveBranchMask;

    /// <summary>已揭晓的唯一分支标识（0 表示尚未揭晓）。</summary>
    public byte ResolvedBranchId;

    /// <summary>构建本次剧本图时的逻辑时刻（秒）。</summary>
    public float BuiltAtSec;

    /// <summary>是否已揭晓具体分支。</summary>
    public bool IsBranchResolved => ResolvedBranchId > 0;

    /// <summary>重置全部计数与状态（不释放任何预分配数组，0 B 分配）。</summary>
    public void Clear()
    {
        ActiveStageCount = 0;
        EdgeCount = 0;
        PrimitiveCount = 0;
        CoupledConstraintCount = 0;
        SlotRuleCount = 0;
        CloneBindingCount = 0;
        TemporalAnchorCount = 0;
        KinematicsOverrideCount = 0;
        SprintWindowCount = 0;
        ActiveBranchMask = 0;
        ResolvedBranchId = 0;
        BuiltAtSec = 0f;

        for (var i = 0; i < MaxStages; i++)
        {
            Stages[i] = new ChoreographyStageNode
            {
                StageIndex = (byte)i,
                IsActive = false,
                StartSec = float.PositiveInfinity,
                ResolveSec = float.NegativeInfinity,
                SlotRuleIndex = -1,
                LinkedReturnStageIndex = byte.MaxValue
            };
        }
    }

    /// <summary>按分身实体 ID 反查绑定的真实玩家实体 ID（零堆分配）。</summary>
    public bool TryResolvePlayerFromClone(ulong cloneEntityId, out ulong playerEntityId)
    {
        if (cloneEntityId != 0)
        {
            for (var i = 0; i < CloneBindingCount; i++)
            {
                if (CloneBindings[i].CloneEntityId == cloneEntityId)
                {
                    playerEntityId = CloneBindings[i].PlayerEntityId;
                    return true;
                }
            }
        }

        playerEntityId = 0;
        return false;
    }

    /// <summary>按玩家实体 ID 查询关联的分身投影记录（零堆分配）。</summary>
    public bool TryGetCloneBindingForPlayer(ulong playerEntityId, out CloneBindingEntry binding)
    {
        if (playerEntityId != 0)
        {
            for (var i = 0; i < CloneBindingCount; i++)
            {
                if (CloneBindings[i].PlayerEntityId == playerEntityId)
                {
                    binding = CloneBindings[i];
                    return true;
                }
            }
        }

        binding = default;
        return false;
    }

    /// <summary>提取指定阶段与分支在 <paramref name="nowSec"/> 时刻仍生效（尚未由 ActionEffect 解封清除）的危险原语切片，返回写入条数。</summary>
    public int CopyActiveHazards(
        byte stageIndex,
        byte branchId,
        float nowSec,
        Span<HazardPrimitive> destination)
    {
        var count = 0;
        for (var i = 0; i < PrimitiveCount && count < destination.Length; i++)
        {
            ref readonly var item = ref Primitives[i];
            if (item.StageIndex != stageIndex)
                continue;
            if (item.BranchId != 0 && branchId != 0 && item.BranchId != branchId)
                continue;
            if (item.IsReleasedByActionEffect && nowSec >= item.SafeReentryAtSec)
                continue;
            if (nowSec >= item.SafeReentryAtSec && item.SafeReentryAtSec > 0f && item.IsTrailingWave)
                continue;

            destination[count++] = item.Hazard;
        }

        return count;
    }

    /// <summary>判断图中是否存在指定起止阶段与类别的有向边（零堆分配）。</summary>
    public bool HasEdge(byte fromStage, byte toStage, ChoreographyEdgeKind kind)
    {
        for (var i = 0; i < EdgeCount; i++)
        {
            ref readonly var edge = ref Edges[i];
            if (edge.FromStage == fromStage && edge.ToStage == toStage && edge.Kind == kind)
                return true;
        }

        return false;
    }
}

/// <summary>
/// Layer 1 因果剧本图构建器：将 8 类绝本正交原语 + <see cref="StrategyProfile"/> + 150ms <see cref="LatencyBudgetModel"/>
/// 零堆分配展开为多阶段有向图 <c>S_0 → ... → S_{m-1}</c>，支持分身投影、短/中/长 Debuff 波次与传染链展开、
/// 友方水晶 Minkowski 禁区、回返反向交集边、未揭晓左右刀条件分支以及 <c>ActionEffect</c> 即时解封穿尾波。
/// </summary>
public sealed class ChoreographyGraphBuilder
{
    private readonly int[] _stagePrimitiveCounts = new int[ChoreographyGraph.MaxStages];
    private readonly float[] _stageMinStart = new float[ChoreographyGraph.MaxStages];
    private readonly float[] _stageMaxResolve = new float[ChoreographyGraph.MaxStages];
    private readonly bool[] _stageTouched = new bool[ChoreographyGraph.MaxStages];
    private readonly sbyte[] _stageSlotRuleIdx = new sbyte[ChoreographyGraph.MaxStages];
    private readonly bool[] _stageHasReturnBackEdge = new bool[ChoreographyGraph.MaxStages];
    private readonly byte[] _stageLinkedReturnStage = new byte[ChoreographyGraph.MaxStages];

    /// <summary>
    /// 执行 Layer 1 剧本图零堆分配展开（就地填充预分配的 <paramref name="graph"/>）。
    /// </summary>
    public void Build(
        ChoreographySubmissionBuffer input,
        StrategyProfile strategy,
        ReadOnlySpan<TacticalAllyPose> partyPoses,
        LatencyBudgetModel latencyBudget,
        float nowSec,
        Vector2 arenaCenterXZ,
        ChoreographyGraph graph)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(strategy);
        ArgumentNullException.ThrowIfNull(graph);

        graph.Clear();
        graph.BuiltAtSec = nowSec;
        graph.ResolvedBranchId = input.ResolvedBranchId;

        for (var s = 0; s < ChoreographyGraph.MaxStages; s++)
        {
            _stagePrimitiveCounts[s] = 0;
            _stageMinStart[s] = float.PositiveInfinity;
            _stageMaxResolve[s] = float.NegativeInfinity;
            _stageTouched[s] = false;
            _stageSlotRuleIdx[s] = -1;
            _stageHasReturnBackEdge[s] = false;
            _stageLinkedReturnStage[s] = byte.MaxValue;
        }

        byte discoveredBranches = 0;

        // 1. 优先构建 Player ↔ Clone 映射并展开分身延迟回放规则。
        ExpandCloneProjections(input, latencyBudget, graph, ref discoveredBranches);

        // 2. 展开槽位分配规则（并应用 StrategyProfile 的顺逆时针/基准北向旋转）。
        ExpandSlotRules(input, strategy, arenaCenterXZ, graph, ref discoveredBranches);

        // 3. 展开短/中/长倒计时 Debuff 与多轮传染链状态机。
        ExpandDebuffWaves(input, partyPoses, graph, ref discoveredBranches);

        // 4. 展开耦合关系约束（距离带 / 极值引导 / 友方水晶 Minkowski 禁区膨胀）。
        ExpandCoupledConstraints(input, graph, ref discoveredBranches);

        // 5. 展开 Return 回返锚点、Y 字模板落点、定身前朝向锁与反向交集边 S_ret → S_place。
        ExpandTemporalAnchors(input, strategy, latencyBudget, arenaCenterXZ, graph, ref discoveredBranches);

        // 6. 展开多波步进穿尾序列，并对收到 ActionEffect 确认的波次即时归零解封。
        ExpandTrailingWaves(input, latencyBudget, nowSec, graph, ref discoveredBranches);

        // 7. 展开运动学覆写（静止/热病/冻结提前截断、凝视提前锁向、击退+强移）。
        ExpandKinematicsOverrides(input, latencyBudget, graph, ref discoveredBranches);

        // 8. 收集疾跑窗口声明（合并流派内嵌窗口声明）。
        ExpandSprintWindows(input, strategy, graph, ref discoveredBranches);

        // 9. 汇总分支掩码并连接因果前向边 S_k → S_{k+1} 与条件分支边。
        if (input.ResolvedBranchId > 0)
        {
            graph.ActiveBranchMask = (byte)(1 << Math.Min(input.ResolvedBranchId, (byte)7));
        }
        else
        {
            graph.ActiveBranchMask = input.ActiveBranchMask != 0 ? input.ActiveBranchMask : discoveredBranches;
        }

        FinalizeStagesAndEdges(graph, discoveredBranches);
    }

    private bool IsBranchAllowed(byte itemBranchId, byte resolvedBranchId, byte activeBranchMask)
    {
        if (itemBranchId == 0)
            return true;

        if (resolvedBranchId > 0)
            return itemBranchId == resolvedBranchId;

        if (activeBranchMask != 0)
            return (activeBranchMask & (1 << Math.Min(itemBranchId, (byte)7))) != 0;

        return true;
    }

    private void TouchStage(byte stageIndex, float startSec, float resolveSec)
    {
        var s = Math.Min(stageIndex, (byte)(ChoreographyGraph.MaxStages - 1));
        _stageTouched[s] = true;
        if (float.IsFinite(startSec) && startSec < _stageMinStart[s])
            _stageMinStart[s] = startSec;
        if (float.IsFinite(resolveSec) && resolveSec > _stageMaxResolve[s])
            _stageMaxResolve[s] = resolveSec;
    }

    private static void RecordBranch(byte branchId, ref byte discoveredBranches)
    {
        if (branchId is > 0 and <= 7)
            discoveredBranches |= (byte)(1 << branchId);
    }

    private void ExpandCloneProjections(
        ChoreographySubmissionBuffer input,
        LatencyBudgetModel latencyBudget,
        ChoreographyGraph graph,
        ref byte discoveredBranches)
    {
        // 第一遍：写入 Player ↔ Clone 映射表，供搭档实体反查。
        for (var i = 0; i < input.CloneRuleCount; i++)
        {
            ref readonly var rule = ref input.CloneRules[i];
            if (!IsBranchAllowed(rule.BranchId, input.ResolvedBranchId, input.ActiveBranchMask))
                continue;

            RecordBranch(rule.BranchId, ref discoveredBranches);
            var stage = ClampStage(rule.StageIndex);
            var replayAt = rule.EffectiveReplayAtSec;
            var dur = rule.DurationSec > 0.01f ? rule.DurationSec : 0.35f;
            var projectedAnchor = rule.HasExplicitAnchor
                ? rule.ProjectedAnchorXZ
                : rule.ProjectPoint(rule.CloneOriginXZ);
            var projectedFacing = rule.ProjectFacing(rule.CloneFacingRad);

            TouchStage(stage, rule.ObservedAtSec, replayAt + dur);

            if (graph.CloneBindingCount < ChoreographyGraph.MaxCloneBindings)
            {
                graph.CloneBindings[graph.CloneBindingCount++] = new CloneBindingEntry
                {
                    PlayerEntityId = rule.PlayerEntityId,
                    CloneEntityId = rule.CloneEntityId,
                    MappedPartnerPlayerId = rule.PartnerEntityId,
                    ReplayAtSec = replayAt,
                    ProjectedAnchorXZ = projectedAnchor,
                    ProjectedFacingRad = projectedFacing,
                    ProjectedKind = rule.ProjectedKind,
                    StageIndex = stage
                };
            }
        }

        // 第二遍：把分身搭档 ID 反查为真实玩家实体 ID，并展开分身延迟危险原语与静止/移动命令。
        for (var i = 0; i < input.CloneRuleCount; i++)
        {
            ref readonly var rule = ref input.CloneRules[i];
            if (!IsBranchAllowed(rule.BranchId, input.ResolvedBranchId, input.ActiveBranchMask))
                continue;

            var stage = ClampStage(rule.StageIndex);
            var replayAt = rule.EffectiveReplayAtSec;
            var dur = rule.DurationSec > 0.01f ? rule.DurationSec : 0.35f;

            // 若 PartnerEntityId 指向另一分身，将其反查回真实玩家 ID。
            if (rule.PartnerEntityId != 0 && graph.TryResolvePlayerFromClone(rule.PartnerEntityId, out var mappedPartner))
            {
                for (var b = 0; b < graph.CloneBindingCount; b++)
                {
                    if (graph.CloneBindings[b].CloneEntityId == rule.CloneEntityId
                        && graph.CloneBindings[b].StageIndex == stage)
                    {
                        graph.CloneBindings[b] = graph.CloneBindings[b] with { MappedPartnerPlayerId = mappedPartner };
                    }
                }
            }

            if (rule.HasProjectedHazard)
            {
                var projOrigin = rule.ProjectPoint(rule.ProjectedHazard.Origin);
                var projSecondary = rule.ProjectedHazard.Kind == HazardKind.Capsule
                    ? rule.ProjectPoint(rule.ProjectedHazard.SecondaryPoint)
                    : rule.ProjectedHazard.SecondaryPoint;
                var projFacing = rule.ProjectFacing(rule.ProjectedHazard.FacingRadians);

                var replayedHazard = rule.ProjectedHazard with
                {
                    Origin = projOrigin,
                    SecondaryPoint = projSecondary,
                    FacingRadians = projFacing,
                    StartSec = replayAt,
                    EndSec = replayAt + dur,
                    OwnerEntityId = rule.PlayerEntityId != 0 ? rule.PlayerEntityId : rule.ProjectedHazard.OwnerEntityId
                };

                EmitPrimitive(
                    graph,
                    new ExpandedChoreographyPrimitive
                    {
                        SourceRuleId = rule.RuleId,
                        StageIndex = stage,
                        BranchId = rule.BranchId,
                        Hazard = replayedHazard,
                        IsFromCloneProjection = true,
                        SafeReentryAtSec = replayAt + dur
                    });
            }

            if (rule.ProjectedKind is CloneProjectedMechanicKind.StillnessCommand or CloneProjectedMechanicKind.MoveCommand)
            {
                var kind = rule.ProjectedKind == CloneProjectedMechanicKind.StillnessCommand
                    ? KinematicsOverrideKind.Stillness
                    : KinematicsOverrideKind.MustMove;
                var leadSec = kind == KinematicsOverrideKind.Stillness
                    ? latencyBudget.ComputeStillnessPreCutSec()
                    : 0.25f;

                EmitKinematicsOverride(
                    graph,
                    new ExpandedKinematicsOverride
                    {
                        Spec = new KinematicsOverrideSpec
                        {
                            RuleId = rule.RuleId,
                            StageIndex = stage,
                            BranchId = rule.BranchId,
                            Kind = kind,
                            TargetEntityId = rule.PlayerEntityId,
                            StartSec = replayAt,
                            EndSec = replayAt + dur
                        },
                        EffectiveLeadStartSec = MathF.Max(0f, replayAt - leadSec),
                        FallbackReleaseSec = replayAt + dur + LatencyBudgetModel.StillnessReleaseFallbackSec
                    });
            }
        }
    }

    private void ExpandSlotRules(
        ChoreographySubmissionBuffer input,
        StrategyProfile strategy,
        Vector2 arenaCenterXZ,
        ChoreographyGraph graph,
        ref byte discoveredBranches)
    {
        Span<ChoreographySlotCandidate> transformedSlots = stackalloc ChoreographySlotCandidate[SlotAssignmentRule.MaxSlots];

        for (var i = 0; i < input.SlotRuleCount; i++)
        {
            ref readonly var rule = ref input.SlotRules[i];
            if (!IsBranchAllowed(rule.BranchId, input.ResolvedBranchId, input.ActiveBranchMask))
                continue;

            RecordBranch(rule.BranchId, ref discoveredBranches);
            var stage = ClampStage(rule.StageIndex);
            TouchStage(stage, rule.ActivateAtSec, rule.ResolveAtSec);

            if (graph.SlotRuleCount >= ChoreographyGraph.MaxStages)
                continue;

            var center = rule.ArenaCenterXZ != Vector2.Zero ? rule.ArenaCenterXZ : arenaCenterXZ;
            var count = rule.CopySlotsTo(transformedSlots);

            if (rule.ApplyStrategyRotation || MathF.Abs(rule.RotationOffsetRad) > 1e-5f)
            {
                for (var s = 0; s < count; s++)
                {
                    var slot = transformedSlots[s];
                    var nextAnchor = rule.ApplyStrategyRotation
                        ? strategy.ApplyStrategyTransform(slot.AnchorXZ, center, rule.RotationOffsetRad)
                        : RotatePoint(slot.AnchorXZ, center, rule.RotationOffsetRad);
                    transformedSlots[s] = slot with { AnchorXZ = nextAnchor };
                }
            }

            var storedIndex = graph.SlotRuleCount++;
            graph.SlotRules[storedIndex] = SlotAssignmentRule.Create(
                rule.RuleId,
                stage,
                rule.ActivateAtSec,
                rule.ResolveAtSec,
                rule.Mode,
                transformedSlots[..count],
                center,
                rule.RotationOffsetRad,
                rule.ApplyStrategyRotation,
                rule.PairMinDistanceYalms,
                rule.PairMaxDistanceYalms,
                rule.EnforceNonCrossing,
                rule.EnforceRoleBalance,
                rule.BranchId);

            if (_stageSlotRuleIdx[stage] < 0)
                _stageSlotRuleIdx[stage] = (sbyte)storedIndex;
        }
    }

    private void ExpandDebuffWaves(
        ChoreographySubmissionBuffer input,
        ReadOnlySpan<TacticalAllyPose> partyPoses,
        ChoreographyGraph graph,
        ref byte discoveredBranches)
    {
        for (var i = 0; i < input.DebuffRuleCount; i++)
        {
            ref readonly var rule = ref input.DebuffRules[i];
            if (!IsBranchAllowed(rule.BranchId, input.ResolvedBranchId, input.ActiveBranchMask))
                continue;

            RecordBranch(rule.BranchId, ref discoveredBranches);

            var totalWaves = Math.Clamp((int)(rule.TotalWaves == 0 ? 1 : rule.TotalWaves), 1, ChoreographyGraph.MaxStages);
            var snapDur = rule.SnapshotDurationSec > 0.01f ? rule.SnapshotDurationSec : 0.35f;
            var ownerPos = rule.HasFixedAnchor
                ? rule.AnchorXZ
                : ResolveEntityPosition(rule.OwnerEntityId, partyPoses, rule.AnchorXZ);
            var ownerFacing = ResolveEntityFacing(rule.OwnerEntityId, partyPoses);

            var baseOffset = rule.Tier switch
            {
                DebuffTier.Short => 0,
                DebuffTier.Medium => 1,
                DebuffTier.Long => 2,
                _ => rule.WaveIndex
            };

            for (var w = 0; w < totalWaves; w++)
            {
                var waveIdx = (byte)(rule.IsContagionChain ? rule.WaveIndex + w : baseOffset + w);
                var stage = ClampStage((byte)(rule.BaseStageIndex + (rule.IsContagionChain ? w : baseOffset)));
                var resolveSec = rule.FirstResolveAtSec + (w * MathF.Max(0f, rule.WaveIntervalSec));
                var startSec = MathF.Max(rule.AppliedAtSec, resolveSec - snapDur);

                TouchStage(stage, startSec, resolveSec + snapDur);

                var certainty = rule.HasFixedAnchor
                    ? HazardCertainty.DeterministicStatic
                    : HazardCertainty.AllyOwnedDynamic;

                if (rule.Behavior == DebuffWaveBehavior.GazeOrigin)
                {
                    EmitKinematicsOverride(
                        graph,
                        new ExpandedKinematicsOverride
                        {
                            Spec = new KinematicsOverrideSpec
                            {
                                RuleId = rule.RuleId,
                                StageIndex = stage,
                                BranchId = rule.BranchId,
                                Kind = KinematicsOverrideKind.GazeAway,
                                TargetEntityId = 0,
                                StartSec = resolveSec,
                                EndSec = resolveSec + snapDur,
                                SourceOriginXZ = ownerPos,
                                GazeHalfAngleRad = rule.HalfAngleRad > 0.01f ? rule.HalfAngleRad : MathF.PI * 0.25f
                            },
                            EffectiveLeadStartSec = MathF.Max(0f, resolveSec - 0.30f),
                            FallbackReleaseSec = resolveSec + snapDur
                        });
                }
                else
                {
                    var hazard = BuildDebuffHazard(in rule, ownerPos, ownerFacing, resolveSec, resolveSec + snapDur, certainty, waveIdx);
                    EmitPrimitive(
                        graph,
                        new ExpandedChoreographyPrimitive
                        {
                            SourceRuleId = rule.RuleId,
                            StageIndex = stage,
                            BranchId = rule.BranchId,
                            Hazard = hazard,
                            WaveIndex = waveIdx,
                            SafeReentryAtSec = resolveSec + snapDur
                        });
                }

                if (rule.IsContagionChain && w + 1 < totalWaves)
                {
                    var nextStage = ClampStage((byte)(rule.BaseStageIndex + w + 1));
                    EmitEdge(
                        graph,
                        new ChoreographyStageEdge
                        {
                            FromStage = stage,
                            ToStage = nextStage,
                            Kind = ChoreographyEdgeKind.ContagionChain,
                            SourceRuleId = rule.RuleId,
                            BranchId = rule.BranchId
                        });
                }
            }
        }
    }

    private void ExpandCoupledConstraints(
        ChoreographySubmissionBuffer input,
        ChoreographyGraph graph,
        ref byte discoveredBranches)
    {
        for (var i = 0; i < input.CoupledConstraintCount; i++)
        {
            ref readonly var constraint = ref input.CoupledConstraints[i];
            if (!IsBranchAllowed(constraint.BranchId, input.ResolvedBranchId, input.ActiveBranchMask))
                continue;

            RecordBranch(constraint.BranchId, ref discoveredBranches);
            var stage = ClampStage(constraint.StageIndex);
            TouchStage(stage, constraint.ActivateAtSec, constraint.ResolveAtSec);

            if (graph.CoupledConstraintCount < ChoreographyGraph.MaxCoupledConstraints)
                graph.CoupledConstraints[graph.CoupledConstraintCount++] = constraint;

            // 友方水晶/友方实体保护禁区：展开为 Minkowski 和膨胀圆（ProtectedRadius + PlayerAoeRadius）。
            if (constraint.Kind == CoupledConstraintKind.FriendlyExclusionMinkowski)
            {
                var minkowskiR = constraint.EffectiveMinkowskiExclusionRadiusYalms;
                if (minkowskiR > 0.05f)
                {
                    var hazard = HazardPrimitive.CreateCircle(
                        constraint.StaticAnchorXZ,
                        minkowskiR,
                        constraint.ActivateAtSec,
                        constraint.ResolveAtSec,
                        HazardCertainty.DeterministicStatic,
                        constraint.EntityBId,
                        constraint.RuleId,
                        dangerWeight: MathF.Max(2f, constraint.Weight));

                    EmitPrimitive(
                        graph,
                        new ExpandedChoreographyPrimitive
                        {
                            SourceRuleId = constraint.RuleId,
                            StageIndex = stage,
                            BranchId = constraint.BranchId,
                            Hazard = hazard,
                            IsFriendlyExclusion = true,
                            SafeReentryAtSec = constraint.ResolveAtSec
                        });
                }
            }
        }
    }

    private void ExpandTemporalAnchors(
        ChoreographySubmissionBuffer input,
        StrategyProfile strategy,
        LatencyBudgetModel latencyBudget,
        Vector2 arenaCenterXZ,
        ChoreographyGraph graph,
        ref byte discoveredBranches)
    {
        var returnPreLockSec = latencyBudget.ComputeFacingPreLockSec(isReturnStun: true);

        for (var i = 0; i < input.TemporalAnchorCount; i++)
        {
            ref readonly var anchor = ref input.TemporalAnchors[i];
            if (!IsBranchAllowed(anchor.BranchId, input.ResolvedBranchId, input.ActiveBranchMask))
                continue;

            RecordBranch(anchor.BranchId, ref discoveredBranches);
            var placeStage = ClampStage(anchor.PlacementStageIndex);
            var returnStage = ClampStage(anchor.ReturnStageIndex);
            var stunSec = anchor.EffectiveStunAtSec;

            TouchStage(placeStage, anchor.PlaceAtSec, anchor.PlaceAtSec + 0.5f);
            TouchStage(returnStage, stunSec, anchor.ReturnAtSec + 0.5f);

            // 解析有效锚点：已实测记录 > Y 字流派模板 > 显式规划坐标。
            var effectiveAnchor = anchor.DesiredAnchorXZ;
            var templateFacing = anchor.LockedFacingRad;
            if (anchor.HasRecordedAnchor)
            {
                effectiveAnchor = anchor.RecordedAnchorXZ;
            }
            else if (anchor.UseStrategyYAnchorTemplate
                     && strategy.TryGetYAnchor(anchor.TemplateSlotIndex, arenaCenterXZ, out var yAnchor, out var yFacing))
            {
                effectiveAnchor = yAnchor;
                templateFacing = yFacing;
            }

            // 解析定身前朝向锁定（自动背对回返后的凝视源，或使用显式锁向）。
            var resolvedFacing = templateFacing;
            var hasGazeArc = false;
            var gazeArc = default(ForbiddenFacingArc);

            if (anchor.FaceAwayFromGazeSource)
            {
                var away = effectiveAnchor - anchor.GazeSourceXZ;
                if (away.LengthSquared() > 1e-6f)
                    resolvedFacing = MathF.Atan2(away.X, away.Y);

                var halfAngle = anchor.GazeHalfAngleRad > 0.01f ? anchor.GazeHalfAngleRad : MathF.PI * 0.25f;
                gazeArc = ForbiddenFacingArc.FromGazeSource(
                    effectiveAnchor,
                    anchor.GazeSourceXZ,
                    halfAngle,
                    stunSec,
                    anchor.ReturnAtSec + 0.5f,
                    isReturnStun: true);
                hasGazeArc = true;
            }

            if (graph.TemporalAnchorCount < ChoreographyGraph.MaxTemporalAnchors)
            {
                graph.TemporalAnchors[graph.TemporalAnchorCount++] = new ExpandedTemporalAnchor
                {
                    SourceRuleId = anchor.RuleId,
                    OwnerEntityId = anchor.OwnerEntityId,
                    PlacementStageIndex = placeStage,
                    ReturnStageIndex = returnStage,
                    BranchId = anchor.BranchId,
                    PlaceAtSec = anchor.PlaceAtSec,
                    StunAtSec = stunSec,
                    ReturnAtSec = anchor.ReturnAtSec,
                    FacingPreLockStartSec = MathF.Max(0f, stunSec - returnPreLockSec),
                    HasRecordedAnchor = anchor.HasRecordedAnchor,
                    EffectiveAnchorXZ = effectiveAnchor,
                    ToleranceYalms = anchor.EffectiveToleranceYalms,
                    RequiresPreStunFacingLock = anchor.RequiresPreStunFacingLock || anchor.FaceAwayFromGazeSource,
                    ResolvedLockedFacingRad = resolvedFacing,
                    GazeForbiddenArc = gazeArc,
                    HasGazeForbiddenArc = hasGazeArc
                };
            }

            // 反向交集边：ReturnStage → PlacementStage（告知 Layer 3 在放置回返点时即须与回返时刻安全集求交）。
            if (anchor.RequireBackwardIntersection && returnStage != placeStage)
            {
                _stageHasReturnBackEdge[placeStage] = true;
                _stageLinkedReturnStage[placeStage] = returnStage;
                EmitEdge(
                    graph,
                    new ChoreographyStageEdge
                    {
                        FromStage = returnStage,
                        ToStage = placeStage,
                        Kind = ChoreographyEdgeKind.BackwardReturnIntersection,
                        SourceRuleId = anchor.RuleId,
                        BranchId = anchor.BranchId
                    });
            }
        }
    }

    private void ExpandTrailingWaves(
        ChoreographySubmissionBuffer input,
        LatencyBudgetModel latencyBudget,
        float nowSec,
        ChoreographyGraph graph,
        ref byte discoveredBranches)
    {
        var predictedMarginSec = latencyBudget.ComputeTrailingReentryMarginSec(confirmedByActionEffect: false);
        var confirmedMarginSec = latencyBudget.ComputeTrailingReentryMarginSec(confirmedByActionEffect: true);

        for (var i = 0; i < input.TrailingWaveCount; i++)
        {
            ref readonly var spec = ref input.TrailingWaves[i];
            if (!IsBranchAllowed(spec.BranchId, input.ResolvedBranchId, input.ActiveBranchMask))
                continue;

            RecordBranch(spec.BranchId, ref discoveredBranches);
            var stage = ClampStage(spec.StageIndex);
            var waveCount = Math.Clamp((int)(spec.WaveCount == 0 ? 1 : spec.WaveCount), 1, 16);
            var activeDur = spec.ActiveDurationSec > 0.01f ? spec.ActiveDurationSec : 0.10f;
            var interval = MathF.Max(0.10f, spec.WaveIntervalSec);

            for (var w = 0; w < waveCount; w++)
            {
                var waveOrigin = spec.OriginXZ + (spec.StepVectorXZ * w);
                var snapAt = spec.FirstWaveSnapAtSec + (interval * w);
                var isConfirmed = spec.IsWaveConfirmedByActionEffect(w);

                // 实测 ActionEffect 到达即刻解封（0ms 反向延迟裕度）；未实测外推脉冲波按 120ms 抖动预留。
                var safeReentrySec = isConfirmed
                    ? MathF.Min(snapAt + activeDur, spec.ConfirmedResolvedAtSec) + confirmedMarginSec
                    : snapAt + activeDur + predictedMarginSec;

                TouchStage(stage, spec.FirstWaveSnapAtSec, safeReentrySec);

                // 若实测 ActionEffect 已在 nowSec 或之前完成确认，仍写入记录但标记 IsReleasedByActionEffect=true，
                // 且 EndSec 收缩至 safeReentrySec，CopyActiveHazards 在 nowSec >= safeReentrySec 时立即放行穿尾！
                var hazardEndSec = isConfirmed ? MathF.Min(safeReentrySec, nowSec) : safeReentrySec;
                var hazard = BuildTrailingWaveHazard(in spec, waveOrigin, snapAt, MathF.Max(snapAt, hazardEndSec), w);

                EmitPrimitive(
                    graph,
                    new ExpandedChoreographyPrimitive
                    {
                        SourceRuleId = spec.RuleId,
                        StageIndex = stage,
                        BranchId = spec.BranchId,
                        Hazard = hazard,
                        IsTrailingWave = true,
                        WaveIndex = (byte)w,
                        IsReleasedByActionEffect = isConfirmed,
                        SafeReentryAtSec = safeReentrySec
                    });
            }
        }
    }

    private void ExpandKinematicsOverrides(
        ChoreographySubmissionBuffer input,
        LatencyBudgetModel latencyBudget,
        ChoreographyGraph graph,
        ref byte discoveredBranches)
    {
        var stillnessLead = latencyBudget.ComputeStillnessPreCutSec();
        var gazeLead = latencyBudget.ComputeFacingPreLockSec(isReturnStun: false);

        for (var i = 0; i < input.KinematicsOverrideCount; i++)
        {
            ref readonly var spec = ref input.KinematicsOverrides[i];
            if (!IsBranchAllowed(spec.BranchId, input.ResolvedBranchId, input.ActiveBranchMask))
                continue;

            RecordBranch(spec.BranchId, ref discoveredBranches);
            var stage = ClampStage(spec.StageIndex);
            TouchStage(stage, spec.StartSec, spec.EndSec);

            var leadSec = spec.Kind switch
            {
                KinematicsOverrideKind.Stillness or KinematicsOverrideKind.Pyretic or KinematicsOverrideKind.DeepFreeze => stillnessLead,
                KinematicsOverrideKind.GazeAway or KinematicsOverrideKind.ForcedMarch or KinematicsOverrideKind.KnockbackThenForcedMarch => gazeLead,
                _ => 0f
            };

            var fallbackRelease = spec.Kind is KinematicsOverrideKind.Stillness or KinematicsOverrideKind.Pyretic or KinematicsOverrideKind.DeepFreeze
                ? spec.EndSec + LatencyBudgetModel.StillnessReleaseFallbackSec
                : spec.EndSec;

            EmitKinematicsOverride(
                graph,
                new ExpandedKinematicsOverride
                {
                    Spec = spec,
                    EffectiveLeadStartSec = MathF.Max(0f, spec.StartSec - leadSec),
                    FallbackReleaseSec = fallbackRelease
                });
        }
    }

    private void ExpandSprintWindows(
        ChoreographySubmissionBuffer input,
        StrategyProfile strategy,
        ChoreographyGraph graph,
        ref byte discoveredBranches)
    {
        for (var i = 0; i < input.SprintWindowCount; i++)
        {
            ref readonly var decl = ref input.SprintWindows[i];
            if (!IsBranchAllowed(decl.BranchId, input.ResolvedBranchId, input.ActiveBranchMask))
                continue;

            RecordBranch(decl.BranchId, ref discoveredBranches);
            var stage = ClampStage(decl.StageIndex);
            var endSec = decl.DeadlineSec > 0f ? decl.DeadlineSec : decl.WindowEndSec;
            TouchStage(stage, decl.WindowStartSec, endSec);

            var isMandatory = decl.IsMandatory
                              || decl.Priority == SprintDirectivePriority.MandatoryHard
                              || strategy.MatchesSprintReservationTag(decl.Tag);

            if (graph.SprintWindowCount < ChoreographyGraph.MaxSprintWindows)
            {
                graph.SprintWindows[graph.SprintWindowCount++] = decl with
                {
                    StageIndex = stage,
                    IsMandatory = isMandatory
                };
            }
        }

        if (strategy.SprintWindows is not null)
        {
            for (var i = 0; i < strategy.SprintWindows.Count && graph.SprintWindowCount < ChoreographyGraph.MaxSprintWindows; i++)
            {
                var dto = strategy.SprintWindows[i];
                if (dto is null)
                    continue;

                graph.SprintWindows[graph.SprintWindowCount++] = dto.ToDeclaration(ruleId: (uint)(0x7000_0000u + (uint)i));
            }
        }
    }

    private void FinalizeStagesAndEdges(ChoreographyGraph graph, byte discoveredBranches)
    {
        var activeCount = 0;
        var prevActiveStage = -1;

        for (var s = 0; s < ChoreographyGraph.MaxStages; s++)
        {
            if (!_stageTouched[s])
                continue;

            graph.Stages[s] = new ChoreographyStageNode
            {
                StageIndex = (byte)s,
                IsActive = true,
                StartSec = float.IsFinite(_stageMinStart[s]) ? _stageMinStart[s] : 0f,
                ResolveSec = float.IsFinite(_stageMaxResolve[s]) ? _stageMaxResolve[s] : 0f,
                HasSlotRule = _stageSlotRuleIdx[s] >= 0,
                SlotRuleIndex = _stageSlotRuleIdx[s],
                HasBackwardReturnIntersection = _stageHasReturnBackEdge[s],
                LinkedReturnStageIndex = _stageLinkedReturnStage[s],
                PrimitiveCount = _stagePrimitiveCounts[s]
            };

            if (prevActiveStage >= 0)
            {
                if (graph.ResolvedBranchId == 0 && discoveredBranches != 0)
                {
                    // 未揭晓条件分支（如左右刀）：为每个活跃分支显式生成 ConditionalBranch 边，待揭晓后自动剪枝。
                    var branchMask = graph.ActiveBranchMask != 0 ? graph.ActiveBranchMask : discoveredBranches;
                    for (byte b = 1; b <= 7; b++)
                    {
                        if ((branchMask & (1 << b)) == 0)
                            continue;

                        EmitEdge(
                            graph,
                            new ChoreographyStageEdge
                            {
                                FromStage = (byte)prevActiveStage,
                                ToStage = (byte)s,
                                Kind = ChoreographyEdgeKind.ConditionalBranch,
                                BranchId = b
                            });
                    }
                }

                EmitEdge(
                    graph,
                    new ChoreographyStageEdge
                    {
                        FromStage = (byte)prevActiveStage,
                        ToStage = (byte)s,
                        Kind = ChoreographyEdgeKind.CausalForward,
                        BranchId = graph.ResolvedBranchId
                    });
            }

            prevActiveStage = s;
            activeCount++;
        }

        graph.ActiveStageCount = activeCount;
    }

    private void EmitPrimitive(ChoreographyGraph graph, in ExpandedChoreographyPrimitive item)
    {
        if (graph.PrimitiveCount >= ChoreographyGraph.MaxPrimitives)
            return;

        graph.Primitives[graph.PrimitiveCount++] = item;
        _stagePrimitiveCounts[ClampStage(item.StageIndex)]++;
    }

    private static void EmitEdge(ChoreographyGraph graph, in ChoreographyStageEdge edge)
    {
        if (graph.EdgeCount >= ChoreographyGraph.MaxEdges)
            return;

        // 简单去重避免重复边占位。
        for (var i = 0; i < graph.EdgeCount; i++)
        {
            ref readonly var existing = ref graph.Edges[i];
            if (existing.FromStage == edge.FromStage
                && existing.ToStage == edge.ToStage
                && existing.Kind == edge.Kind
                && existing.BranchId == edge.BranchId)
            {
                return;
            }
        }

        graph.Edges[graph.EdgeCount++] = edge;
    }

    private static void EmitKinematicsOverride(ChoreographyGraph graph, in ExpandedKinematicsOverride item)
    {
        if (graph.KinematicsOverrideCount >= ChoreographyGraph.MaxKinematicsOverrides)
            return;

        graph.KinematicsOverrides[graph.KinematicsOverrideCount++] = item;
    }

    private static HazardPrimitive BuildDebuffHazard(
        in DebuffWaveExpander rule,
        Vector2 origin,
        float facing,
        float startSec,
        float endSec,
        HazardCertainty certainty,
        byte waveIdx)
    {
        var hazardId = (rule.RuleId << 4) | waveIdx;
        var outerR = rule.OuterRadiusYalms > 0.1f ? rule.OuterRadiusYalms : 5f;
        return rule.Behavior switch
        {
            DebuffWaveBehavior.DonutSafeInner => HazardPrimitive.CreateDonut(
                origin,
                rule.InnerRadiusYalms > 0.1f ? rule.InnerRadiusYalms : 4f,
                MathF.Max(outerR, rule.InnerRadiusYalms + 2f),
                startSec,
                endSec,
                certainty,
                rule.OwnerEntityId,
                hazardId),
            DebuffWaveBehavior.ConeBait => HazardPrimitive.CreateCone(
                origin,
                facing,
                outerR,
                rule.HalfAngleRad > 0.01f ? rule.HalfAngleRad : MathF.PI / 6f,
                startSec,
                endSec,
                certainty,
                rule.OwnerEntityId,
                hazardId),
            _ => HazardPrimitive.CreateCircle(
                origin,
                outerR,
                startSec,
                endSec,
                certainty,
                rule.OwnerEntityId,
                hazardId)
        };
    }

    private static HazardPrimitive BuildTrailingWaveHazard(
        in TrailingWaveSpec spec,
        Vector2 waveOrigin,
        float startSec,
        float endSec,
        int waveIndex)
    {
        var id = (spec.RuleId << 4) | (uint)(waveIndex & 0xF);
        return spec.ShapeKind switch
        {
            HazardKind.Rect => HazardPrimitive.CreateRect(
                waveOrigin,
                spec.FacingRad,
                spec.Param1 > 0.1f ? spec.Param1 : 10f,
                spec.Param2 > 0.1f ? spec.Param2 : 4f,
                spec.Param3,
                startSec,
                endSec,
                HazardCertainty.DeterministicStatic,
                0,
                id),
            HazardKind.Cross => HazardPrimitive.CreateCross(
                waveOrigin,
                spec.FacingRad,
                spec.Param1 > 0.1f ? spec.Param1 : 10f,
                spec.Param2 > 0.1f ? spec.Param2 : 3f,
                startSec,
                endSec,
                HazardCertainty.DeterministicStatic,
                0,
                id),
            HazardKind.Donut => HazardPrimitive.CreateDonut(
                waveOrigin,
                spec.Param2,
                spec.Param1 > 0.1f ? spec.Param1 : 8f,
                startSec,
                endSec,
                HazardCertainty.DeterministicStatic,
                0,
                id),
            _ => HazardPrimitive.CreateCircle(
                waveOrigin,
                spec.Param1 > 0.1f ? spec.Param1 : 6f,
                startSec,
                endSec,
                HazardCertainty.DeterministicStatic,
                0,
                id)
        };
    }

    private static Vector2 ResolveEntityPosition(ulong entityId, ReadOnlySpan<TacticalAllyPose> poses, Vector2 fallback)
    {
        if (entityId != 0)
        {
            for (var i = 0; i < poses.Length; i++)
            {
                if (poses[i].EntityId == entityId)
                    return poses[i].PositionXZ;
            }
        }

        return fallback;
    }

    private static float ResolveEntityFacing(ulong entityId, ReadOnlySpan<TacticalAllyPose> poses)
    {
        if (entityId != 0)
        {
            for (var i = 0; i < poses.Length; i++)
            {
                if (poses[i].EntityId == entityId)
                    return poses[i].FacingRad;
            }
        }

        return 0f;
    }

    private static Vector2 RotatePoint(Vector2 point, Vector2 center, float angleRad)
    {
        var rel = point - center;
        var cos = MathF.Cos(angleRad);
        var sin = MathF.Sin(angleRad);
        return center + new Vector2((rel.X * cos) - (rel.Y * sin), (rel.X * sin) + (rel.Y * cos));
    }

    private static byte ClampStage(byte stageIndex) =>
        Math.Min(stageIndex, (byte)(ChoreographyGraph.MaxStages - 1));
}
