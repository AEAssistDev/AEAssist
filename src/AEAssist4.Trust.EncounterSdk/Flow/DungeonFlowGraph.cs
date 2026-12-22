using System.Numerics;

namespace AEAssist4.Trust.EncounterSdk.Flow;

/// <summary>
/// 不可变副本流程图：保存全部强类型节点与按职能定制的行为矩阵（运行期查询零堆分配）。
/// </summary>
public sealed class DungeonFlowGraph
{
    private readonly DungeonFlowNode[] _nodes;
    private readonly NpcRoleBehaviorProfile[] _roleProfiles;

    internal DungeonFlowGraph(DungeonFlowNode[] nodes, NpcRoleBehaviorProfile[] roleProfiles)
    {
        _nodes = nodes ?? [];
        _roleProfiles = roleProfiles;
    }

    /// <summary>图内节点总数。</summary>
    public int NodeCount => _nodes.Length;

    /// <summary>起始节点（图为空时返回 null）。</summary>
    public DungeonFlowNode? EntryNode => _nodes.Length > 0 ? _nodes[0] : null;

    /// <summary>只读节点切片。</summary>
    public ReadOnlySpan<DungeonFlowNode> Nodes => _nodes;

    /// <summary>按节点 ID 查找节点（零堆分配）。</summary>
    public DungeonFlowNode? FindNode(string? nodeId)
    {
        if (string.IsNullOrEmpty(nodeId))
            return null;

        for (var i = 0; i < _nodes.Length; i++)
        {
            if (string.Equals(_nodes[i].NodeId, nodeId, StringComparison.Ordinal))
                return _nodes[i];
        }
        return null;
    }

    /// <summary>按节点 ID 查找节点下标（未找到返回 -1）。</summary>
    public int FindNodeIndex(string? nodeId)
    {
        if (string.IsNullOrEmpty(nodeId))
            return -1;

        for (var i = 0; i < _nodes.Length; i++)
        {
            if (string.Equals(_nodes[i].NodeId, nodeId, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    /// <summary>获取指定职能的生效行为参数配置（优先返回副本自定义覆盖，否则使用标准默认矩阵）。</summary>
    public NpcRoleBehaviorProfile GetRoleProfile(NpcRoleCategory role)
    {
        var idx = (int)role;
        if ((uint)idx < (uint)_roleProfiles.Length)
            return _roleProfiles[idx];
        return NpcRoleBehaviorProfile.ForRole(role);
    }
}

/// <summary>
/// 强类型流式 C# NPC 副本流程构建器接口。
/// </summary>
public interface IDungeonFlowBuilder
{
    /// <summary>追加一个小怪波次推进节点。</summary>
    IDungeonFlowBuilder AddPull(
        string nodeId,
        Vector3 gatherPos,
        PullPolicy pullPolicy = PullPolicy.NpcTankLead,
        float maxNpcHealerDistanceYalms = 25f,
        bool dragAggroToNpcTank = true,
        Vector3[]? waypoints = null,
        float clearRadiusYalms = 18f);

    /// <summary>追加一个静态 DataId 场景交互节点。</summary>
    IDungeonFlowBuilder AddInteract(
        string nodeId,
        uint dataId,
        Vector3? interactPos = null,
        bool inCombatAllowed = false,
        bool requiresYesNo = false,
        float maxInteractDistanceYalms = 4f);

    /// <summary>追加一个由副本黑板动态决定目标的交互节点（如溶洞珊瑚开关）。</summary>
    IDungeonFlowBuilder AddDynamicInteract(
        string nodeId,
        string blackboardKey,
        bool inCombatAllowed = false,
        bool requiresYesNo = false,
        float maxInteractDistanceYalms = 4f);

    /// <summary>追加一个与 <typeparamref name="TBossModule"/> 强类型编译绑定的 Boss 战节点。</summary>
    IDungeonFlowBuilder AddBoss<TBossModule>(
        string nodeId,
        uint primaryDataId,
        SdkArenaBounds arenaBounds,
        Vector3 engagePos,
        bool waitForNpcParty = true,
        float followNpcOracleWeight = 0.6f,
        string? bossModuleKey = null)
        where TBossModule : EncounterModule;

    /// <summary>追加一个按模块键引用的 Boss 战节点。</summary>
    IDungeonFlowBuilder AddBoss(
        string nodeId,
        string bossModuleKey,
        uint primaryDataId,
        SdkArenaBounds arenaBounds,
        Vector3 engagePos,
        bool waitForNpcParty = true,
        float followNpcOracleWeight = 0.6f);

    /// <summary>追加一个捷径/升降梯/返回/切图过场节点。</summary>
    IDungeonFlowBuilder AddTransition(
        string nodeId,
        TransitionKind kind,
        Vector3 targetPos,
        uint interactDataId = 0u,
        Vector3 expectedTargetPos = default,
        float timeoutSec = 20f);

    /// <summary>追加一个条件分支门节点。</summary>
    IDungeonFlowBuilder AddBranchGate(
        string nodeId,
        string branchKey,
        DungeonBranchPredicate condition,
        string trueTargetNodeId,
        string falseTargetNodeId);

    /// <summary>覆盖指定职能在本副本中的行为参数矩阵。</summary>
    IDungeonFlowBuilder ConfigureRole(NpcRoleCategory role, NpcRoleBehaviorProfile profile);

    /// <summary>显式重写从 <paramref name="fromNodeId"/> 到 <paramref name="toNodeId"/> 的后继链接。</summary>
    IDungeonFlowBuilder Link(string fromNodeId, string toNodeId);

    /// <summary>编译生成不可变副本流程图。</summary>
    DungeonFlowGraph Build();
}

/// <summary>
/// <see cref="IDungeonFlowBuilder"/> 的标准实现：默认按声明顺序自动串联非分支节点，支持显式 <see cref="Link"/> 覆盖。
/// </summary>
public sealed class DungeonFlowBuilder : IDungeonFlowBuilder
{
    private readonly List<DungeonFlowNode> _nodes = new();
    private readonly List<(string From, string To)> _explicitLinks = new();
    private readonly NpcRoleBehaviorProfile[] _roleProfiles;

    /// <summary>构造流式副本流程构建器。</summary>
    public DungeonFlowBuilder()
    {
        _roleProfiles =
        [
            NpcRoleBehaviorProfile.ForRole(NpcRoleCategory.Tank),
            NpcRoleBehaviorProfile.ForRole(NpcRoleCategory.Healer),
            NpcRoleBehaviorProfile.ForRole(NpcRoleCategory.Melee),
            NpcRoleBehaviorProfile.ForRole(NpcRoleCategory.Ranged),
            NpcRoleBehaviorProfile.ForRole(NpcRoleCategory.Caster)
        ];
    }

    /// <inheritdoc />
    public IDungeonFlowBuilder AddPull(
        string nodeId,
        Vector3 gatherPos,
        PullPolicy pullPolicy = PullPolicy.NpcTankLead,
        float maxNpcHealerDistanceYalms = 25f,
        bool dragAggroToNpcTank = true,
        Vector3[]? waypoints = null,
        float clearRadiusYalms = 18f)
    {
        _nodes.Add(new PullNode(nodeId, gatherPos, pullPolicy, maxNpcHealerDistanceYalms, dragAggroToNpcTank, waypoints, clearRadiusYalms));
        return this;
    }

    /// <inheritdoc />
    public IDungeonFlowBuilder AddInteract(
        string nodeId,
        uint dataId,
        Vector3? interactPos = null,
        bool inCombatAllowed = false,
        bool requiresYesNo = false,
        float maxInteractDistanceYalms = 4f)
    {
        _nodes.Add(new InteractNode(
            nodeId,
            dataId,
            string.Empty,
            interactPos ?? Vector3.Zero,
            interactPos.HasValue,
            inCombatAllowed,
            requiresYesNo,
            maxInteractDistanceYalms));
        return this;
    }

    /// <inheritdoc />
    public IDungeonFlowBuilder AddDynamicInteract(
        string nodeId,
        string blackboardKey,
        bool inCombatAllowed = false,
        bool requiresYesNo = false,
        float maxInteractDistanceYalms = 4f)
    {
        _nodes.Add(new InteractNode(
            nodeId,
            0u,
            blackboardKey,
            Vector3.Zero,
            hasStaticPos: false,
            inCombatAllowed,
            requiresYesNo,
            maxInteractDistanceYalms));
        return this;
    }

    /// <inheritdoc />
    public IDungeonFlowBuilder AddBoss<TBossModule>(
        string nodeId,
        uint primaryDataId,
        SdkArenaBounds arenaBounds,
        Vector3 engagePos,
        bool waitForNpcParty = true,
        float followNpcOracleWeight = 0.6f,
        string? bossModuleKey = null)
        where TBossModule : EncounterModule
    {
        var key = !string.IsNullOrWhiteSpace(bossModuleKey) ? bossModuleKey : typeof(TBossModule).Name;
        _nodes.Add(new BossNode(
            nodeId,
            key,
            typeof(TBossModule),
            primaryDataId,
            arenaBounds,
            engagePos,
            waitForNpcParty,
            followNpcOracleWeight));
        return this;
    }

    /// <inheritdoc />
    public IDungeonFlowBuilder AddBoss(
        string nodeId,
        string bossModuleKey,
        uint primaryDataId,
        SdkArenaBounds arenaBounds,
        Vector3 engagePos,
        bool waitForNpcParty = true,
        float followNpcOracleWeight = 0.6f)
    {
        _nodes.Add(new BossNode(
            nodeId,
            bossModuleKey,
            null,
            primaryDataId,
            arenaBounds,
            engagePos,
            waitForNpcParty,
            followNpcOracleWeight));
        return this;
    }

    /// <inheritdoc />
    public IDungeonFlowBuilder AddTransition(
        string nodeId,
        TransitionKind kind,
        Vector3 targetPos,
        uint interactDataId = 0u,
        Vector3 expectedTargetPos = default,
        float timeoutSec = 20f)
    {
        _nodes.Add(new TransitionNode(nodeId, kind, targetPos, interactDataId, expectedTargetPos, timeoutSec));
        return this;
    }

    /// <inheritdoc />
    public IDungeonFlowBuilder AddBranchGate(
        string nodeId,
        string branchKey,
        DungeonBranchPredicate condition,
        string trueTargetNodeId,
        string falseTargetNodeId)
    {
        _nodes.Add(new BranchGateNode(nodeId, branchKey, condition, trueTargetNodeId, falseTargetNodeId));
        return this;
    }

    /// <inheritdoc />
    public IDungeonFlowBuilder ConfigureRole(NpcRoleCategory role, NpcRoleBehaviorProfile profile)
    {
        var idx = (int)role;
        if ((uint)idx < (uint)_roleProfiles.Length)
            _roleProfiles[idx] = profile;
        return this;
    }

    /// <inheritdoc />
    public IDungeonFlowBuilder Link(string fromNodeId, string toNodeId)
    {
        _explicitLinks.Add((fromNodeId, toNodeId));
        return this;
    }

    /// <inheritdoc />
    public DungeonFlowGraph Build()
    {
        var nodes = _nodes.ToArray();
        for (var i = 0; i < nodes.Length - 1; i++)
        {
            if (nodes[i].Kind != DungeonFlowNodeKind.BranchGate && string.IsNullOrEmpty(nodes[i].NextNodeId))
                nodes[i].NextNodeId = nodes[i + 1].NodeId;
        }

        for (var i = 0; i < _explicitLinks.Count; i++)
        {
            var (fromId, toId) = _explicitLinks[i];
            for (var n = 0; n < nodes.Length; n++)
            {
                if (string.Equals(nodes[n].NodeId, fromId, StringComparison.Ordinal))
                {
                    nodes[n].NextNodeId = toId;
                    break;
                }
            }
        }

        var profilesCopy = new NpcRoleBehaviorProfile[_roleProfiles.Length];
        Array.Copy(_roleProfiles, profilesCopy, _roleProfiles.Length);
        return new DungeonFlowGraph(nodes, profilesCopy);
    }
}
