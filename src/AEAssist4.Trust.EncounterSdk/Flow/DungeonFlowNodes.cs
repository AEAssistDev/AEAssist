using System.Numerics;

namespace AEAssist4.Trust.EncounterSdk.Flow;

/// <summary>
/// 副本流程节点类别。
/// </summary>
public enum DungeonFlowNodeKind : byte
{
    /// <summary>小怪推进与清怪节点。</summary>
    Pull = 0,
    /// <summary>场景物件交互节点（支持静态 DataId 或黑板动态解析）。</summary>
    Interact = 1,
    /// <summary>Boss 战节点（强类型关联 <see cref="EncounterModule"/>）。</summary>
    Boss = 2,
    /// <summary>捷径/升降梯/返回/切图过场节点。</summary>
    Transition = 3,
    /// <summary>条件分支路由门节点。</summary>
    BranchGate = 4
}

/// <summary>
/// 场景传送/过场类别。
/// </summary>
public enum TransitionKind : byte
{
    /// <summary>捷径传送点。</summary>
    Shortcut = 0,
    /// <summary>升降梯/机关平台。</summary>
    Lift = 1,
    /// <summary>返回技能（Return）。</summary>
    ReturnSpell = 2,
    /// <summary>跨区传送门/切图点。</summary>
    ZoneChange = 3
}

/// <summary>
/// 副本流程条件分支委托（支持只读 ref struct <see cref="DungeonFlowWorldView"/>，零装箱）。
/// </summary>
public delegate bool DungeonBranchPredicate(in DungeonFlowWorldView world, DungeonFlowBlackboard blackboard);

/// <summary>
/// 副本流程图节点抽象基类。
/// </summary>
public abstract class DungeonFlowNode
{
    /// <summary>构造流程节点。</summary>
    protected DungeonFlowNode(string nodeId, DungeonFlowNodeKind kind)
    {
        NodeId = string.IsNullOrWhiteSpace(nodeId)
            ? throw new ArgumentException("NodeId cannot be null or whitespace.", nameof(nodeId))
            : nodeId;
        Kind = kind;
    }

    /// <summary>节点稳定唯一标识。</summary>
    public string NodeId { get; }

    /// <summary>节点类别。</summary>
    public DungeonFlowNodeKind Kind { get; }

    /// <summary>默认后继节点 ID（空串表示终点）。</summary>
    public string NextNodeId { get; internal set; } = string.Empty;
}

/// <summary>
/// 小怪波次推进节点。
/// </summary>
public sealed class PullNode : DungeonFlowNode
{
    /// <summary>构造小怪推进节点。</summary>
    public PullNode(
        string nodeId,
        Vector3 gatherPos,
        PullPolicy pullPolicy = PullPolicy.NpcTankLead,
        float maxNpcHealerDistanceYalms = 25f,
        bool dragAggroToNpcTank = true,
        Vector3[]? waypoints = null,
        float clearRadiusYalms = 18f)
        : base(nodeId, DungeonFlowNodeKind.Pull)
    {
        GatherPos = gatherPos;
        PullPolicy = pullPolicy;
        MaxNpcHealerDistanceYalms = MathF.Max(5f, maxNpcHealerDistanceYalms);
        DragAggroToNpcTank = dragAggroToNpcTank;
        Waypoints = waypoints ?? [];
        ClearRadiusYalms = MathF.Max(3f, clearRadiusYalms);
    }

    /// <summary>拉怪策略。</summary>
    public PullPolicy PullPolicy { get; }

    /// <summary>聚怪目标三维坐标。</summary>
    public Vector3 GatherPos { get; }

    /// <summary>与 NPC 治疗保持的最大距离（雅尔姆）。</summary>
    public float MaxNpcHealerDistanceYalms { get; }

    /// <summary>引到小怪仇恨时是否拖回给 NPC 坦克。</summary>
    public bool DragAggroToNpcTank { get; }

    /// <summary>沿途可选推进路点。</summary>
    public Vector3[] Waypoints { get; }

    /// <summary>判定当前波次清怪完成的扫描半径。</summary>
    public float ClearRadiusYalms { get; }
}

/// <summary>
/// 场景物件交互节点（支持静态 DataId 或通过 <see cref="DungeonFlowBlackboard"/> 动态读取，例如溶洞珊瑚颜色）。
/// </summary>
public sealed class InteractNode : DungeonFlowNode
{
    /// <summary>构造交互节点。</summary>
    public InteractNode(
        string nodeId,
        uint dataId,
        string blackboardKey,
        Vector3 interactPos,
        bool hasStaticPos,
        bool inCombatAllowed = false,
        bool requiresYesNo = false,
        float maxInteractDistanceYalms = 4f)
        : base(nodeId, DungeonFlowNodeKind.Interact)
    {
        DataId = dataId;
        BlackboardKey = blackboardKey ?? string.Empty;
        BlackboardKeyHash = SdkMath.Fnv1a64(BlackboardKey);
        InteractPos = interactPos;
        HasStaticPos = hasStaticPos;
        InCombatAllowed = inCombatAllowed;
        RequiresYesNo = requiresYesNo;
        MaxInteractDistanceYalms = MathF.Max(1.5f, maxInteractDistanceYalms);
    }

    /// <summary>静态目标物件 DataId（0 表示从黑板动态解析）。</summary>
    public uint DataId { get; }

    /// <summary>黑板动态目标键（存目标 DataId 或 EntityId）。</summary>
    public string BlackboardKey { get; }

    /// <summary>黑板键预计算 FNV-1a 哈希（热路径零分配）。</summary>
    public ulong BlackboardKeyHash { get; }

    /// <summary>预设交互坐标。</summary>
    public Vector3 InteractPos { get; }

    /// <summary>是否提供了静态交互坐标。</summary>
    public bool HasStaticPos { get; }

    /// <summary>是否允许在战斗中直接交互。</summary>
    public bool InCombatAllowed { get; }

    /// <summary>交互后是否需自动确认 Yes/No 弹窗。</summary>
    public bool RequiresYesNo { get; }

    /// <summary>最大允许交互距离。</summary>
    public float MaxInteractDistanceYalms { get; }

    /// <summary>结合运行期黑板解析本次实际应交互的 DataId（静态优先，静态为 0 时查黑板）。</summary>
    public uint ResolveDataId(DungeonFlowBlackboard blackboard)
    {
        if (DataId != 0u)
            return DataId;
        if (BlackboardKeyHash != 0UL && blackboard.TryGetInt64(BlackboardKeyHash, out var dynamicId) && dynamicId > 0)
            return (uint)dynamicId;
        return 0u;
    }
}

/// <summary>
/// Boss 战节点（与具体 <see cref="EncounterModule"/> 强类型编译绑定）。
/// </summary>
public sealed class BossNode : DungeonFlowNode
{
    /// <summary>构造 Boss 战节点。</summary>
    public BossNode(
        string nodeId,
        string bossModuleKey,
        Type? bossModuleType,
        uint primaryDataId,
        SdkArenaBounds arenaBounds,
        Vector3 engagePos,
        bool waitForNpcParty = true,
        float followNpcOracleWeight = 0.6f)
        : base(nodeId, DungeonFlowNodeKind.Boss)
    {
        BossModuleKey = bossModuleKey ?? string.Empty;
        BossModuleType = bossModuleType;
        PrimaryDataId = primaryDataId;
        ArenaBounds = arenaBounds;
        EngagePos = engagePos;
        WaitForNpcParty = waitForNpcParty;
        FollowNpcOracleWeight = Math.Clamp(followNpcOracleWeight, 0f, 1f);
    }

    /// <summary>Boss 机制模块唯一键。</summary>
    public string BossModuleKey { get; }

    /// <summary>强类型绑定的 <see cref="EncounterModule"/> CLR 类型（可空，仅用于同包编译期类型安全引用）。</summary>
    public Type? BossModuleType { get; }

    /// <summary>主 Boss DataId。</summary>
    public uint PrimaryDataId { get; }

    /// <summary>Boss 战场地边界。</summary>
    public SdkArenaBounds ArenaBounds { get; }

    /// <summary>开战前入场集合坐标。</summary>
    public Vector3 EngagePos { get; }

    /// <summary>开战前是否等待亲信小队全员进入边界。</summary>
    public bool WaitForNpcParty { get; }

    /// <summary>Boss 战中跟随亲信 NPC 参考点软势场权重。</summary>
    public float FollowNpcOracleWeight { get; }
}

/// <summary>
/// 场景传送/捷径/升降梯/返回过场节点。
/// </summary>
public sealed class TransitionNode : DungeonFlowNode
{
    /// <summary>构造过场节点。</summary>
    public TransitionNode(
        string nodeId,
        TransitionKind transitionKind,
        Vector3 targetPos,
        uint interactDataId = 0u,
        Vector3 expectedTargetPos = default,
        float timeoutSec = 20f)
        : base(nodeId, DungeonFlowNodeKind.Transition)
    {
        TransitionKind = transitionKind;
        TargetPos = targetPos;
        InteractDataId = interactDataId;
        ExpectedTargetPos = expectedTargetPos;
        TimeoutSec = MathF.Max(1f, timeoutSec);
    }

    /// <summary>传送类别。</summary>
    public TransitionKind TransitionKind { get; }

    /// <summary>触发传送前需要移动到的坐标。</summary>
    public Vector3 TargetPos { get; }

    /// <summary>需交互的捷径/升降梯 DataId（0 表示触碰或施放返回技能）。</summary>
    public uint InteractDataId { get; }

    /// <summary>传送完成后的预期落点坐标（用于检测过场成功）。</summary>
    public Vector3 ExpectedTargetPos { get; }

    /// <summary>超时秒数。</summary>
    public float TimeoutSec { get; }
}

/// <summary>
/// 条件分支跳转节点（根据世界视图与副本黑板状态决定下一个节点）。
/// </summary>
public sealed class BranchGateNode : DungeonFlowNode
{
    /// <summary>构造条件分支门节点。</summary>
    public BranchGateNode(
        string nodeId,
        string branchKey,
        DungeonBranchPredicate condition,
        string trueTargetNodeId,
        string falseTargetNodeId)
        : base(nodeId, DungeonFlowNodeKind.BranchGate)
    {
        BranchKey = branchKey ?? string.Empty;
        Condition = condition ?? throw new ArgumentNullException(nameof(condition));
        TrueTargetNodeId = trueTargetNodeId ?? string.Empty;
        FalseTargetNodeId = falseTargetNodeId ?? string.Empty;
    }

    /// <summary>分支诊断键名（ASCII）。</summary>
    public string BranchKey { get; }

    /// <summary>分支求值条件。</summary>
    public DungeonBranchPredicate Condition { get; }

    /// <summary>条件为真时跳转的目标节点 ID。</summary>
    public string TrueTargetNodeId { get; }

    /// <summary>条件为假时跳转的目标节点 ID。</summary>
    public string FalseTargetNodeId { get; }

    /// <summary>求值并返回下一目标节点 ID（零堆分配）。</summary>
    public string EvaluateNextNodeId(in DungeonFlowWorldView world, DungeonFlowBlackboard blackboard) =>
        Condition(in world, blackboard) ? TrueTargetNodeId : FalseTargetNodeId;
}
