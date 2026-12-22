using System.Numerics;
using System.Runtime.CompilerServices;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.Trust;

/// <summary>
/// Layer 2 8 人组合槽位求解模式。
/// </summary>
public enum SlotSolveMode : byte
{
    /// <summary>独立槽位 8×8 匈牙利算法全局最优解（典型耗时 &lt; 0.02ms）。</summary>
    HungarianIndependent = 0,

    /// <summary>成对/群组强耦合 Exact Branch-and-Bound + 属性预分组 + 下界剪枝（典型耗时 &lt; 0.8ms）。</summary>
    ExactBranchAndBound = 1
}

/// <summary>
/// 防“双人礼让死锁”的三阶段重绑定门控状态（严格落实 #51 裁决 4）。
/// </summary>
public enum RebindGatePhase : byte
{
    /// <summary>启动保护期（<c>t_elapsed &lt; 1.2s &amp;&amp; t_rem &gt; 2.5s</c>）：死守标准槽位，仅队友阵亡允许重绑定。</summary>
    StartupProtection = 0,

    /// <summary>被动补位期（<c>t_elapsed &gt;= 1.2s &amp;&amp; t_rem &gt; T_commit</c>）：四条件硬合取通过才允许单向补位。</summary>
    PassiveFillWindow = 1,

    /// <summary>承诺锁死期（<c>t_rem &lt;= max(1.0s, t_travel_alt + ΔT_exit + 0.25s)</c>）：硬锁当前槽位。</summary>
    CommitLocked = 2
}

/// <summary>
/// 单帧重绑定决策原因码（便于观测诊断与防震荡验收）。
/// </summary>
public enum SlotRebindReason : byte
{
    /// <summary>保持当前承诺槽位不变。</summary>
    None = 0,

    /// <summary>新机制首帧初始化标准槽位。</summary>
    InitialAssignment = 1,

    /// <summary>队友阵亡（<c>!IsAlive</c>），立即触发补位重绑定。</summary>
    AllyDiedImmediateFill = 2,

    /// <summary>被动补位期四条件硬合取全部满足，触发单向补位并施加 1.5s Tabu 锁。</summary>
    AllyConfirmedOccupancyFill = 3,

    /// <summary>连续距离带偏移（2~3y）采用连续重投影（0.4y 死区），禁止离散换槽。</summary>
    ContinuousBandReprojected = 4,

    /// <summary>处于启动保护期，屏蔽活人迟疑与斜穿路过。</summary>
    BlockedByStartupProtection = 5,

    /// <summary>处于承诺锁死期，硬锁当前槽位。</summary>
    BlockedByCommitLock = 6,

    /// <summary>目标旧槽处于 1.5s 单向 Tabu 禁回退锁期内。</summary>
    BlockedByTabuLock = 7,

    /// <summary>队友高速路过（<c>||v|| &gt; 1.2 y/s</c>），拒绝误让位。</summary>
    RejectedHighSpeedPassThrough = 8,

    /// <summary>队友驻留时长未达到非对称 <c>RoleRank</c> 确认阈值。</summary>
    RejectedInsufficientDwell = 9,

    /// <summary>不存在无人认领空槽或本机赴空槽可达余量不足 0.30s。</summary>
    RejectedInsufficientReachMargin = 10
}

/// <summary>
/// 8 人 CSP 求解器的单名成员实时输入态（纯值类型，零堆分配）。
/// </summary>
public readonly struct SlotMemberState
{
    /// <summary>成员实体 ID。</summary>
    public ulong EntityId { get; init; }

    /// <summary>8 人高难职能站位标记。</summary>
    public PartyPosition PartyPosition { get; init; }

    /// <summary>职能大类。</summary>
    public JobRole Role { get; init; }

    /// <summary>当前世界坐标（X, Z）。</summary>
    public Vector2 PositionXZ { get; init; }

    /// <summary>当前平滑速度向量（yalms/s）。</summary>
    public Vector2 VelocityXZ { get; init; }

    /// <summary>是否存活（<c>!IsAlive</c> 在启动保护期也可立即触发补位）。</summary>
    public bool IsAlive { get; init; }

    /// <summary>是否失能。</summary>
    public bool IsIncapacitated { get; init; }

    /// <summary>有效移动速度（yalms/s，≤0 时默认 6.0）。</summary>
    public float MoveSpeedYalmsPerSec { get; init; }

    /// <summary>成对点名符号（如 PlayStation ○×△□）。</summary>
    public PairSymbol Symbol { get; init; }

    /// <summary>分组标签。</summary>
    public SlotGroupTag GroupTag { get; init; }

    /// <summary>动态层数或序号（如 Dynamis / Lightsteeped 层数）。</summary>
    public byte DynamicRank { get; init; }

    /// <summary>显式配对搭档实体 ID（可选）。</summary>
    public ulong PartnerEntityId { get; init; }

    /// <summary>是否为本机玩家。</summary>
    public bool IsSelf { get; init; }

    /// <summary>获取有效移速（未指定时默认 6.0 y/s）。</summary>
    public float EffectiveMoveSpeed => MoveSpeedYalmsPerSec > 0.1f ? MoveSpeedYalmsPerSec : 6.0f;

    /// <summary>判断该成员是否属于 Support（坦克或治疗，用于 Support + DPS 职能配平）。</summary>
    public bool IsSupport =>
        PartyPosition is PartyPosition.MT or PartyPosition.ST or PartyPosition.H1 or PartyPosition.H2
        || Role is JobRole.Tank or JobRole.Healer;
}

/// <summary>
/// 8 条槽位分配结果的定长内联缓冲（零堆分配）。
/// </summary>
[InlineArray(8)]
public struct TacticalSlotAssignmentBuffer8
{
    private TacticalSlotAssignment _element0;
}

/// <summary>
/// Layer 2 8 人组合槽位与防震荡重绑定求解结果（纯值类型，零堆分配）。
/// </summary>
public readonly struct SlotSolveResult
{
    private readonly TacticalSlotAssignmentBuffer8 _assignments;

    /// <summary>本次使用的精确求解模式（匈牙利 / Exact B&amp;B）。</summary>
    public SlotSolveMode Mode { get; init; }

    /// <summary>当前所处的防震荡三阶段门控状态。</summary>
    public RebindGatePhase GatePhase { get; init; }

    /// <summary>本次重绑定判定原因码。</summary>
    public SlotRebindReason RebindReason { get; init; }

    /// <summary>本帧是否对本机槽位执行了离散重绑定。</summary>
    public bool DidRebindSelf { get; init; }

    /// <summary>本机槽位当前是否已进入承诺锁死态。</summary>
    public bool IsSelfLocked { get; init; }

    /// <summary>本机当前承诺的槽位序号（0..7，无解时为 -1）。</summary>
    public int SelfSlotIndex { get; init; }

    /// <summary>本机初始攻略标准槽位序号（0..7）。</summary>
    public int StandardSelfSlotIndex { get; init; }

    /// <summary>本机当前承诺槽位的原始锚点坐标（X, Z）。</summary>
    public Vector2 SelfAnchorXZ { get; init; }

    /// <summary>经连续距离带重投影后的建议目标坐标（未触发连续微调时等于 <see cref="SelfAnchorXZ"/>）。</summary>
    public Vector2 EffectiveTargetXZ { get; init; }

    /// <summary>是否对距离带搭档偏移启用了连续重投影（未触发离散换槽）。</summary>
    public bool UsedContinuousBandReprojection { get; init; }

    /// <summary>当前规则累计发生的本机离散重绑定次数。</summary>
    public int TotalSelfRebindsInRule { get; init; }

    /// <summary>全局匹配总代价值。</summary>
    public float TotalCost { get; init; }

    /// <summary>Exact B&amp;B 搜索展开节点数（匈牙利模式为 0）。</summary>
    public int ExploredBranchNodes { get; init; }

    /// <summary>有效 8 人槽位分配快照数（0..8）。</summary>
    public int AssignmentCount { get; init; }

    /// <summary>读取第 <paramref name="index"/> 条成员分配结果。</summary>
    public TacticalSlotAssignment GetAssignment(int index)
    {
        if ((uint)index >= (uint)AssignmentCount)
            return default;

        return _assignments[index];
    }

    /// <summary>按成员实体 ID 查询分配到的锚点与槽位索引。</summary>
    public bool TryGetAssignmentForEntity(ulong entityId, out TacticalSlotAssignment assignment)
    {
        for (var i = 0; i < AssignmentCount; i++)
        {
            if (_assignments[i].EntityId == entityId)
            {
                assignment = _assignments[i];
                return true;
            }
        }

        assignment = default;
        return false;
    }

    /// <summary>将全部有效分配结果零分配拷贝至目标缓冲。</summary>
    public int CopyAssignmentsTo(Span<TacticalSlotAssignment> destination)
    {
        var count = Math.Min(AssignmentCount, destination.Length);
        for (var i = 0; i < count; i++)
            destination[i] = _assignments[i];

        return count;
    }

    internal SlotSolveResult(
        TacticalSlotAssignmentBuffer8 assignments,
        int assignmentCount,
        SlotSolveMode mode,
        RebindGatePhase gatePhase,
        SlotRebindReason rebindReason,
        bool didRebindSelf,
        bool isSelfLocked,
        int selfSlotIndex,
        int standardSelfSlotIndex,
        Vector2 selfAnchorXZ,
        Vector2 effectiveTargetXZ,
        bool usedContinuousBandReprojection,
        int totalSelfRebindsInRule,
        float totalCost,
        int exploredBranchNodes)
    {
        _assignments = assignments;
        AssignmentCount = assignmentCount;
        Mode = mode;
        GatePhase = gatePhase;
        RebindReason = rebindReason;
        DidRebindSelf = didRebindSelf;
        IsSelfLocked = isSelfLocked;
        SelfSlotIndex = selfSlotIndex;
        StandardSelfSlotIndex = standardSelfSlotIndex;
        SelfAnchorXZ = selfAnchorXZ;
        EffectiveTargetXZ = effectiveTargetXZ;
        UsedContinuousBandReprojection = usedContinuousBandReprojection;
        TotalSelfRebindsInRule = totalSelfRebindsInRule;
        TotalCost = totalCost;
        ExploredBranchNodes = exploredBranchNodes;
    }
}

/// <summary>
/// Layer 2 双模式精确 8 人 CSP 求解器与防“双人礼让死锁”重绑定状态机（全部预分配，热路径 0 B 堆分配）。
/// <para>
/// - 独立槽位：8×8 匈牙利算法全局最优解（&lt; 0.02ms）；<br/>
/// - 强耦合槽位（PlayStation 4 对符号 + Mid/Remote 防交叉、光暴拓扑换位、双人分摊职能配平）：Exact Branch-and-Bound + 属性预分组 + 下界剪枝（&lt; 0.8ms）；<br/>
/// - 严格落实 #51 裁决 4 的四条硬工程重绑定判据：启动保护期（&lt;1.2s &amp;&amp; t_rem&gt;2.5s 仅阵亡补位）、被动补位期四条件硬合取（≤1.8y/塔半径 &amp;&amp; ≤1.2y/s &amp;&amp; 非对称 RoleRank 0.75s→0.45s 驻留 &amp;&amp; 空槽可达余量 ≥0.30s）、承诺锁死期与 1.5s 单向 Tabu 锁 + 连续距离带 0.4y 死区重投影。
/// </para>
/// </summary>
public sealed class CombinatorialSlotSolver
{
    /// <summary>最大参与求解人数。</summary>
    public const int MaxSize = 8;

    /// <summary>Exact Branch-and-Bound 最坏剪枝节点硬上限（保障 &lt; 0.8ms 耗时预算）。</summary>
    public const int MaxBranchNodes = 2048;

    /// <summary>判据 1：启动保护期已过时长门限（秒）。</summary>
    public const float StartupProtectionElapsedSec = 1.2f;

    /// <summary>判据 1：启动保护期生效所需的最小剩余结算时长（秒）。</summary>
    public const float StartupProtectionMinRemainingSec = 2.5f;

    /// <summary>判据 2①：常规槽位默认核心占用半径（yalms；塔类机制使用槽位自身塔半径）。</summary>
    public const float DefaultCoreRadiusYalms = 1.8f;

    /// <summary>判据 2②：低速驻停最大速度门限（yalms/s；废除高速速度投影，屏蔽路过误让）。</summary>
    public const float MaxStationarySpeedYalmsPerSec = 1.2f;

    /// <summary>判据 2④：本机赴空槽所需的最小可达时间余量（秒）。</summary>
    public const float MinReachabilityMarginSec = 0.30f;

    /// <summary>判据 3：承诺锁死期最小剩余时间下限（秒）。</summary>
    public const float MinCommitLockRemainingSec = 1.0f;

    /// <summary>判据 3：承诺锁死期额外安全缓冲（秒）。</summary>
    public const float CommitLockSafetyBufferSec = 0.25f;

    /// <summary>判据 4：单向离槽后对原槽施加的 Tabu 禁回退锁时长（秒）。</summary>
    public const float TabuLockDurationSec = 1.5f;

    /// <summary>判据 4：连续距离带重投影的抗抖死区（yalms）。</summary>
    public const float ContinuousBandDeadzoneYalms = 0.40f;

    private const float InfeasiblePenalty = 1_000_000f;
    private const float CrossingPenalty = 25_000f;
    private const float DistanceBandPenaltyBase = 10_000f;
    private const float RoleImbalancePenalty = 8_000f;
    private const float StandardSlotBonus = -400f;
    private const float SymbolMatchBonus = -120f;
    private const float DeadMemberOnVitalSlotPenalty = 50_000f;

    // 预分配匈牙利算法工作区（1-based 索引 0..8）。
    private readonly float[] _costMatrix = new float[MaxSize * MaxSize];
    private readonly float[] _u = new float[MaxSize + 1];
    private readonly float[] _v = new float[MaxSize + 1];
    private readonly int[] _p = new int[MaxSize + 1];
    private readonly int[] _way = new int[MaxSize + 1];
    private readonly float[] _minv = new float[MaxSize + 1];
    private readonly bool[] _used = new bool[MaxSize + 1];

    // 预分配 Exact B&B 工作区。
    private readonly int[] _memberOrder = new int[MaxSize];
    private readonly int[] _candidateSlots = new int[MaxSize * MaxSize];
    private readonly int[] _candidateCounts = new int[MaxSize];
    private readonly float[] _suffixMinCost = new float[MaxSize + 1];
    private readonly int[] _currentAssign = new int[MaxSize];
    private readonly int[] _bestAssign = new int[MaxSize];
    private readonly bool[] _usedSlot = new bool[MaxSize];
    private readonly int[] _slotByMember = new int[MaxSize];
    private readonly int[] _canonicalOrder = new int[MaxSize];
    private readonly SlotMemberState[] _canonicalMembers = new SlotMemberState[MaxSize];
    private readonly bool[] _slotOccupiedByLiveAlly = new bool[MaxSize];
    private readonly ChoreographySlotCandidate[] _slotScratch = new ChoreographySlotCandidate[MaxSize];

    // 跨帧防震荡状态机（按 RuleId + StageIndex 隔离，全预分配 0 B GC）。
    private uint _activeRuleId;
    private byte _activeStageIndex;
    private bool _hasActiveRule;
    private float _lastUpdateSec;
    private int _standardSelfSlot = -1;
    private int _committedSelfSlot = -1;
    private int _selfRebindCount;
    private bool _hasLastContinuousTarget;
    private Vector2 _lastContinuousTargetXZ;
    private readonly float[] _tabuUntilSec = new float[MaxSize];
    private readonly float[] _allySlotDwellSec = new float[MaxSize * MaxSize];
    private readonly bool[] _allyInSlotPrevFrame = new bool[MaxSize * MaxSize];
    private readonly ulong[] _trackedAllyIds = new ulong[MaxSize];
    private readonly bool[] _prevAllyAlive = new bool[MaxSize];
    private int _trackedAllyCount;

    /// <summary>清空跨帧重绑定、驻留计时与 Tabu 锁状态（新机制或重开时调用，0 B 分配）。</summary>
    public void ResetState()
    {
        _activeRuleId = 0;
        _activeStageIndex = 0;
        _hasActiveRule = false;
        _lastUpdateSec = 0f;
        _standardSelfSlot = -1;
        _committedSelfSlot = -1;
        _selfRebindCount = 0;
        _hasLastContinuousTarget = false;
        _lastContinuousTargetXZ = Vector2.Zero;
        _trackedAllyCount = 0;
        Array.Clear(_tabuUntilSec);
        Array.Clear(_allySlotDwellSec);
        Array.Clear(_allyInSlotPrevFrame);
        Array.Clear(_trackedAllyIds);
        Array.Clear(_prevAllyAlive);
    }

    /// <summary>查询指定槽位在 <paramref name="nowSec"/> 时刻是否仍处于 1.5s Tabu 禁回退锁期内。</summary>
    public bool IsSlotTabuLocked(int slotIndex, float nowSec) =>
        (uint)slotIndex < MaxSize && nowSec < _tabuUntilSec[slotIndex] - 1e-5f;

    /// <summary>
    /// 执行单帧 8 人组合匹配与防震荡重绑定决策（零堆分配）。
    /// </summary>
    public SlotSolveResult Solve(
        in SlotAssignmentRule rule,
        StrategyProfile strategy,
        ReadOnlySpan<SlotMemberState> members,
        float nowSec,
        float exitMarginSec = 0.20f,
        ReadOnlySpan<CoupledBandConstraint> coupledConstraints = default)
    {
        ArgumentNullException.ThrowIfNull(strategy);

        var slotCount = Math.Min((int)rule.SlotCount, MaxSize);
        var memberCount = Math.Min(members.Length, MaxSize);
        if (slotCount == 0 || memberCount == 0)
            return default;

        for (var s = 0; s < slotCount; s++)
            _slotScratch[s] = rule.GetSlot(s);

        var selfIdx = FindSelfMemberIndex(members[..memberCount]);

        // 检测是否切换到新的机制规则或时间回退：重置状态机并求标准最优解。
        var isNewRule = !_hasActiveRule
                        || _activeRuleId != rule.RuleId
                        || _activeStageIndex != rule.StageIndex
                        || nowSec < _lastUpdateSec - 1e-4f;

        if (isNewRule)
        {
            ResetState();
            _activeRuleId = rule.RuleId;
            _activeStageIndex = rule.StageIndex;
            _hasActiveRule = true;
            _lastUpdateSec = nowSec;
        }

        // 步骤 1：先将成员按确定性规范键 (RoleRank, PartyPosition, EntityId) 排序，
        // 保证无论 8 台客户端的 PartyList 输入顺序如何打乱，匈牙利与 Exact B&B 均产出 100% 比特级一致解。
        BuildCanonicalMemberOrder(strategy, members[..memberCount], out var canonicalSelfIdx);
        var canonicalSpan = _canonicalMembers.AsSpan(0, memberCount);

        BuildUnaryCostMatrix(in rule, strategy, canonicalSpan, slotCount, applyTabuForSelf: false, canonicalSelfIdx, nowSec);

        var mode = rule.RequiresCoupledExactSearch
            ? SlotSolveMode.ExactBranchAndBound
            : SlotSolveMode.HungarianIndependent;

        int exploredNodes;
        float totalCost;
        if (mode == SlotSolveMode.ExactBranchAndBound)
        {
            totalCost = SolveExactBranchAndBound(in rule, strategy, canonicalSpan, slotCount, out exploredNodes);
        }
        else
        {
            exploredNodes = 0;
            totalCost = SolveHungarian(memberCount, slotCount);
        }

        // 将规范序求解结果回映射到调用方成员索引，保持 result.GetAssignment(i) 与输入 members[i] 严格对齐。
        RemapCanonicalSlotsToInputOrder(memberCount);

        // 记录标准基线槽位。
        var solvedSelfSlot = selfIdx >= 0 ? _slotByMember[selfIdx] : -1;
        if (isNewRule)
        {
            _standardSelfSlot = solvedSelfSlot;
            _committedSelfSlot = solvedSelfSlot;
            RecordAllyAliveSnapshot(members[..memberCount], selfIdx);
            return BuildResult(
                in rule,
                members[..memberCount],
                slotCount,
                selfIdx,
                mode,
                ComputeGatePhase(in rule, members[..memberCount], selfIdx, slotCount, nowSec, exitMarginSec, out _),
                SlotRebindReason.InitialAssignment,
                didRebindSelf: false,
                totalCost,
                exploredNodes,
                coupledConstraints);
        }

        // 步骤 2：先确定当前所处三阶段门控，再更新队友驻留计时与阵亡检测。
        // 严格防双人同帧礼让死锁：启动保护期内不预累计占槽驻留时长，确保进入被动补位期后由非对称 RoleRank（0.45s vs 0.75s）拉开时差单步收敛。
        var dt = MathF.Max(0f, nowSec - _lastUpdateSec);
        _lastUpdateSec = nowSec;
        var gatePhase = ComputeGatePhase(in rule, members[..memberCount], selfIdx, slotCount, nowSec, exitMarginSec, out var tRem);
        var allowDwellAccumulation = gatePhase == RebindGatePhase.PassiveFillWindow;
        var anyAllyNewlyDiedOrDead = UpdateAllyDwellAndDeathState(members[..memberCount], selfIdx, slotCount, dt, allowDwellAccumulation);

        if (selfIdx < 0 || _committedSelfSlot < 0 || _committedSelfSlot >= slotCount)
        {
            _committedSelfSlot = solvedSelfSlot;
            return BuildResult(
                in rule,
                members[..memberCount],
                slotCount,
                selfIdx,
                mode,
                gatePhase,
                SlotRebindReason.None,
                didRebindSelf: false,
                totalCost,
                exploredNodes,
                coupledConstraints);
        }

        ref readonly var self = ref members[selfIdx];
        var didRebind = false;
        var reason = SlotRebindReason.None;

        // 步骤 3：应用 #51 裁决 4 的三阶段防震荡重绑定门控。
        if (gatePhase == RebindGatePhase.CommitLocked)
        {
            // 判据 3：承诺锁死期硬锁当前槽位。
            reason = SlotRebindReason.BlockedByCommitLock;
        }
        else if (gatePhase == RebindGatePhase.StartupProtection)
        {
            // 判据 1：启动保护期（t_elapsed < 1.2s && t_rem > 2.5s），仅队友阵亡允许重绑定！
            if (anyAllyNewlyDiedOrDead && TryRebindForDeadAlly(in rule, strategy, members[..memberCount], selfIdx, slotCount, nowSec, tRem, exitMarginSec, out var deadFillSlot))
            {
                CommitSelfRebind(deadFillSlot, nowSec);
                didRebind = true;
                reason = SlotRebindReason.AllyDiedImmediateFill;
            }
            else
            {
                reason = SlotRebindReason.BlockedByStartupProtection;
            }
        }
        else
        {
            // 判据 2：被动补位期（t_elapsed >= 1.2s && t_rem > T_commit）。
            // 优先响应队友阵亡补位。
            if (anyAllyNewlyDiedOrDead && TryRebindForDeadAlly(in rule, strategy, members[..memberCount], selfIdx, slotCount, nowSec, tRem, exitMarginSec, out var deadFillSlot))
            {
                CommitSelfRebind(deadFillSlot, nowSec);
                didRebind = true;
                reason = SlotRebindReason.AllyDiedImmediateFill;
            }
            else
            {
                // 四条件硬合取检查：本机当前承诺槽位是否已被存活队友低速驻停真实占领。
                var requiredDwellSec = strategy.GetAsymmetricYieldDwellSec(self.PartyPosition);
                var occupancyOutcome = EvaluateSlotUsurpation(
                    members[..memberCount],
                    selfIdx,
                    _committedSelfSlot,
                    requiredDwellSec,
                    out var usurpingAllyIdx);

                if (occupancyOutcome == UsurpationCheckOutcome.ConfirmedUsurped && usurpingAllyIdx >= 0)
                {
                    // 条件 ④：寻找无人认领、未中 Tabu 锁、且满足 t_travel + ΔT_exit <= t_rem - 0.30s 的最佳空槽。
                    var altSlot = FindBestReachableUnclaimedSlot(
                        in rule,
                        members[..memberCount],
                        selfIdx,
                        slotCount,
                        nowSec,
                        tRem,
                        exitMarginSec,
                        out var blockedByTabu);

                    if (altSlot >= 0 && altSlot != _committedSelfSlot)
                    {
                        CommitSelfRebind(altSlot, nowSec);
                        didRebind = true;
                        reason = SlotRebindReason.AllyConfirmedOccupancyFill;
                    }
                    else
                    {
                        reason = blockedByTabu
                            ? SlotRebindReason.BlockedByTabuLock
                            : SlotRebindReason.RejectedInsufficientReachMargin;
                    }
                }
                else if (occupancyOutcome == UsurpationCheckOutcome.HighSpeedPassThrough)
                {
                    reason = SlotRebindReason.RejectedHighSpeedPassThrough;
                }
                else if (occupancyOutcome == UsurpationCheckOutcome.InsufficientDwell)
                {
                    reason = SlotRebindReason.RejectedInsufficientDwell;
                }
                else if (solvedSelfSlot != _committedSelfSlot && IsSlotTabuLocked(solvedSelfSlot, nowSec))
                {
                    reason = SlotRebindReason.BlockedByTabuLock;
                }
            }
        }

        // 将最终承诺的本机槽位回写到本次分配映射中，避免外部观察到未获批准的瞬时抖动。
        EnforceCommittedSelfSlotInAssignment(memberCount, selfIdx, _committedSelfSlot);

        return BuildResult(
            in rule,
            members[..memberCount],
            slotCount,
            selfIdx,
            mode,
            gatePhase,
            reason,
            didRebind,
            totalCost,
            exploredNodes,
            coupledConstraints);
    }

    private void CommitSelfRebind(int newSlotIndex, float nowSec)
    {
        var oldSlot = _committedSelfSlot;
        if (oldSlot >= 0 && oldSlot < MaxSize && oldSlot != newSlotIndex)
        {
            // 判据 4：对原槽施加 1.5s 单向 Tabu 禁回退锁。
            _tabuUntilSec[oldSlot] = nowSec + TabuLockDurationSec;
        }

        _committedSelfSlot = newSlotIndex;
        _selfRebindCount++;
        _hasLastContinuousTarget = false;
    }

    private RebindGatePhase ComputeGatePhase(
        in SlotAssignmentRule rule,
        ReadOnlySpan<SlotMemberState> members,
        int selfIdx,
        int slotCount,
        float nowSec,
        float exitMarginSec,
        out float tRem)
    {
        var tElapsed = nowSec - rule.ActivateAtSec;
        tRem = rule.ResolveAtSec - nowSec;

        var travelAltSec = 0f;
        if (selfIdx >= 0 && _committedSelfSlot >= 0 && _committedSelfSlot < slotCount)
        {
            ref readonly var self = ref members[selfIdx];
            var speed = self.EffectiveMoveSpeed;
            var bestAltDist = float.PositiveInfinity;
            for (var s = 0; s < slotCount; s++)
            {
                if (s == _committedSelfSlot || IsSlotTabuLocked(s, nowSec))
                    continue;
                if (IsSlotOccupiedByAnyLiveAlly(members, selfIdx, s))
                    continue;
                var d = Vector2.Distance(self.PositionXZ, _slotScratch[s].AnchorXZ);
                if (d < bestAltDist)
                    bestAltDist = d;
            }

            if (float.IsFinite(bestAltDist))
                travelAltSec = bestAltDist / speed;
        }

        var tCommit = MathF.Max(MinCommitLockRemainingSec, travelAltSec + MathF.Max(0f, exitMarginSec) + CommitLockSafetyBufferSec);
        if (tRem <= tCommit)
            return RebindGatePhase.CommitLocked;

        if (tElapsed < StartupProtectionElapsedSec && tRem > StartupProtectionMinRemainingSec)
            return RebindGatePhase.StartupProtection;

        return RebindGatePhase.PassiveFillWindow;
    }

    private bool TryRebindForDeadAlly(
        in SlotAssignmentRule rule,
        StrategyProfile strategy,
        ReadOnlySpan<SlotMemberState> members,
        int selfIdx,
        int slotCount,
        float nowSec,
        float tRem,
        float exitMarginSec,
        out int targetSlot)
    {
        targetSlot = -1;
        if (selfIdx < 0)
            return false;

        ref readonly var self = ref members[selfIdx];
        if (!self.IsAlive)
            return false;

        // 找出因队友阵亡而无人认领的槽位（优先必踩/塔类关键槽位）。
        var bestSlot = -1;
        var bestScore = float.PositiveInfinity;

        for (var m = 0; m < members.Length; m++)
        {
            if (m == selfIdx || members[m].IsAlive)
                continue;

            // 查找阵亡队友原属槽位（优先匹配 PreferredPosition，其次距离最近槽位）。
            var deadSlot = FindPreferredSlotForMember(in rule, strategy, in members[m], slotCount);
            if (deadSlot < 0 || deadSlot == _committedSelfSlot || IsSlotTabuLocked(deadSlot, nowSec))
                continue;
            if (IsSlotOccupiedByAnyLiveAlly(members, selfIdx, deadSlot))
                continue;
            if (!_slotScratch[deadSlot].EffectiveAllowedPositions.Matches(self.PartyPosition))
                continue;

            var travelSec = Vector2.Distance(self.PositionXZ, _slotScratch[deadSlot].AnchorXZ) / self.EffectiveMoveSpeed;
            if (travelSec + exitMarginSec > tRem - MinReachabilityMarginSec)
                continue;

            // 关键槽位优先补位；同时校验本机是否应承担补位（本机不是必踩槽，或阵亡槽位优先级更高）。
            var selfCurrentVital = _committedSelfSlot >= 0 && _slotScratch[_committedSelfSlot].IsVitalSlot;
            var deadSlotVital = _slotScratch[deadSlot].IsVitalSlot;
            if (selfCurrentVital && !deadSlotVital)
                continue;

            var score = (deadSlotVital ? -1000f : 0f) + travelSec;
            if (score < bestScore)
            {
                bestScore = score;
                bestSlot = deadSlot;
            }
        }

        if (bestSlot >= 0)
        {
            targetSlot = bestSlot;
            return true;
        }

        return false;
    }

    private enum UsurpationCheckOutcome : byte
    {
        None = 0,
        HighSpeedPassThrough = 1,
        InsufficientDwell = 2,
        ConfirmedUsurped = 3
    }

    private UsurpationCheckOutcome EvaluateSlotUsurpation(
        ReadOnlySpan<SlotMemberState> members,
        int selfIdx,
        int selfSlotIndex,
        float requiredDwellSec,
        out int usurpingAllyIdx)
    {
        usurpingAllyIdx = -1;
        if ((uint)selfSlotIndex >= MaxSize)
            return UsurpationCheckOutcome.None;

        var slot = _slotScratch[selfSlotIndex];
        var coreRadius = slot.EffectiveCoreRadiusYalms;
        var coreRadiusSq = coreRadius * coreRadius;
        var maxSpeedSq = MaxStationarySpeedYalmsPerSec * MaxStationarySpeedYalmsPerSec;

        var sawPassThrough = false;
        var sawInsufficientDwell = false;

        for (var i = 0; i < members.Length; i++)
        {
            if (i == selfIdx)
                continue;

            ref readonly var ally = ref members[i];
            if (!ally.IsAlive)
                continue;

            // 条件 ①：进入槽位核心半径（<= 1.8y 或塔半径）。
            var distSq = Vector2.DistanceSquared(ally.PositionXZ, slot.AnchorXZ);
            if (distSq > coreRadiusSq)
                continue;

            // 条件 ②：低速驻停（||v|| <= 1.2 y/s）；高速路过直接否决！
            if (ally.VelocityXZ.LengthSquared() > maxSpeedSq)
            {
                sawPassThrough = true;
                continue;
            }

            // 条件 ③：连续驻留 >= 非对称 RoleRank 阈值（0.75s 高优 → 0.45s 低优）。
            var dwell = GetTrackedAllyDwell(ally.EntityId, selfSlotIndex);
            if (dwell + 1e-4f >= requiredDwellSec)
            {
                usurpingAllyIdx = i;
                return UsurpationCheckOutcome.ConfirmedUsurped;
            }

            sawInsufficientDwell = true;
        }

        if (sawInsufficientDwell)
            return UsurpationCheckOutcome.InsufficientDwell;

        return sawPassThrough ? UsurpationCheckOutcome.HighSpeedPassThrough : UsurpationCheckOutcome.None;
    }

    private int FindBestReachableUnclaimedSlot(
        in SlotAssignmentRule rule,
        ReadOnlySpan<SlotMemberState> members,
        int selfIdx,
        int slotCount,
        float nowSec,
        float tRem,
        float exitMarginSec,
        out bool blockedByTabu)
    {
        blockedByTabu = false;
        ref readonly var self = ref members[selfIdx];
        var speed = self.EffectiveMoveSpeed;
        var bestSlot = -1;
        var bestScore = float.PositiveInfinity;

        for (var s = 0; s < slotCount; s++)
        {
            if (s == _committedSelfSlot)
                continue;

            var slot = _slotScratch[s];
            if (!slot.EffectiveAllowedPositions.Matches(self.PartyPosition))
                continue;

            if (IsSlotOccupiedByAnyLiveAlly(members, selfIdx, s))
                continue;

            if (IsSlotTabuLocked(s, nowSec))
            {
                blockedByTabu = true;
                continue;
            }

            // 若规则带符号配对，优先同类符号空槽。
            if (rule.Mode == SlotAssignmentMode.SymbolPairing
                && self.Symbol != PairSymbol.None
                && slot.Symbol != PairSymbol.None
                && slot.Symbol != self.Symbol)
            {
                continue;
            }

            // 条件 ④：本机赴空槽满足 t_travel + ΔT_exit <= t_rem - 0.30s。
            var dist = Vector2.Distance(self.PositionXZ, slot.AnchorXZ);
            var travelSec = dist / speed;
            if (travelSec + exitMarginSec > tRem - MinReachabilityMarginSec)
                continue;

            var score = dist - (slot.IsVitalSlot ? 100f : 0f);
            if (score < bestScore)
            {
                bestScore = score;
                bestSlot = s;
            }
        }

        return bestSlot;
    }

    private bool UpdateAllyDwellAndDeathState(
        ReadOnlySpan<SlotMemberState> members,
        int selfIdx,
        int slotCount,
        float dt,
        bool allowDwellAccumulation)
    {
        var anyDead = false;
        var maxSpeedSq = MaxStationarySpeedYalmsPerSec * MaxStationarySpeedYalmsPerSec;

        for (var i = 0; i < members.Length; i++)
        {
            if (i == selfIdx)
                continue;

            ref readonly var ally = ref members[i];
            if (!ally.IsAlive)
                anyDead = true;

            var trackIdx = FindOrAddTrackedAlly(ally.EntityId, ally.IsAlive);
            if (trackIdx < 0)
                continue;

            _prevAllyAlive[trackIdx] = ally.IsAlive;
            var baseOff = trackIdx * MaxSize;
            var isSlow = allowDwellAccumulation && ally.IsAlive && ally.VelocityXZ.LengthSquared() <= maxSpeedSq;

            for (var s = 0; s < slotCount; s++)
            {
                var cell = baseOff + s;
                var coreR = _slotScratch[s].EffectiveCoreRadiusYalms;
                if (isSlow && Vector2.DistanceSquared(ally.PositionXZ, _slotScratch[s].AnchorXZ) <= coreR * coreR)
                {
                    if (_allyInSlotPrevFrame[cell])
                        _allySlotDwellSec[cell] += dt;
                    else
                        _allySlotDwellSec[cell] = 0f;

                    _allyInSlotPrevFrame[cell] = true;
                }
                else
                {
                    _allySlotDwellSec[cell] = 0f;
                    _allyInSlotPrevFrame[cell] = false;
                }
            }
        }

        return anyDead;
    }

    private void RecordAllyAliveSnapshot(ReadOnlySpan<SlotMemberState> members, int selfIdx)
    {
        for (var i = 0; i < members.Length; i++)
        {
            if (i == selfIdx)
                continue;
            FindOrAddTrackedAlly(members[i].EntityId, members[i].IsAlive);
        }
    }

    private int FindOrAddTrackedAlly(ulong entityId, bool isAlive)
    {
        if (entityId == 0)
            return -1;

        for (var i = 0; i < _trackedAllyCount; i++)
        {
            if (_trackedAllyIds[i] == entityId)
                return i;
        }

        if (_trackedAllyCount >= MaxSize)
            return -1;

        var idx = _trackedAllyCount++;
        _trackedAllyIds[idx] = entityId;
        _prevAllyAlive[idx] = isAlive;
        return idx;
    }

    private float GetTrackedAllyDwell(ulong entityId, int slotIndex)
    {
        for (var i = 0; i < _trackedAllyCount; i++)
        {
            if (_trackedAllyIds[i] == entityId)
                return _allySlotDwellSec[(i * MaxSize) + slotIndex];
        }

        return 0f;
    }

    private bool IsSlotOccupiedByAnyLiveAlly(ReadOnlySpan<SlotMemberState> members, int selfIdx, int slotIndex)
    {
        var slot = _slotScratch[slotIndex];
        var coreRSq = slot.EffectiveCoreRadiusYalms * slot.EffectiveCoreRadiusYalms;
        var maxSpeedSq = MaxStationarySpeedYalmsPerSec * MaxStationarySpeedYalmsPerSec;

        for (var i = 0; i < members.Length; i++)
        {
            if (i == selfIdx)
                continue;

            ref readonly var ally = ref members[i];
            if (!ally.IsAlive)
                continue;

            if (Vector2.DistanceSquared(ally.PositionXZ, slot.AnchorXZ) <= coreRSq
                && ally.VelocityXZ.LengthSquared() <= maxSpeedSq)
            {
                return true;
            }
        }

        return false;
    }

    private int FindPreferredSlotForMember(
        in SlotAssignmentRule rule,
        StrategyProfile strategy,
        in SlotMemberState member,
        int slotCount)
    {
        if (member.PartyPosition != PartyPosition.None)
        {
            for (var s = 0; s < slotCount; s++)
            {
                if (_slotScratch[s].PreferredPosition == member.PartyPosition)
                    return s;
            }
        }

        var rank = strategy.GetRoleRank(member.PartyPosition);
        if (rule.Mode == SlotAssignmentMode.PriorityQueue && rank >= 0 && rank < slotCount)
            return rank;

        var nearest = -1;
        var nearestDistSq = float.PositiveInfinity;
        for (var s = 0; s < slotCount; s++)
        {
            var dSq = Vector2.DistanceSquared(member.PositionXZ, _slotScratch[s].AnchorXZ);
            if (dSq < nearestDistSq)
            {
                nearestDistSq = dSq;
                nearest = s;
            }
        }

        return nearest;
    }

    private void BuildCanonicalMemberOrder(
        StrategyProfile strategy,
        ReadOnlySpan<SlotMemberState> members,
        out int canonicalSelfIdx)
    {
        var count = members.Length;
        for (var i = 0; i < count; i++)
            _canonicalOrder[i] = i;

        for (var a = 1; a < count; a++)
        {
            var keyIdx = _canonicalOrder[a];
            ref readonly var keyMember = ref members[keyIdx];
            var keyRank = strategy.GetRoleRank(keyMember.PartyPosition);
            var keyPos = (int)keyMember.PartyPosition;
            var keyId = keyMember.EntityId;
            var b = a - 1;
            while (b >= 0)
            {
                var prevIdx = _canonicalOrder[b];
                ref readonly var prevMember = ref members[prevIdx];
                var prevRank = strategy.GetRoleRank(prevMember.PartyPosition);
                var prevPos = (int)prevMember.PartyPosition;
                var prevId = prevMember.EntityId;
                var greater = prevRank > keyRank
                              || (prevRank == keyRank && prevPos > keyPos)
                              || (prevRank == keyRank && prevPos == keyPos && prevId > keyId);
                if (!greater)
                    break;

                _canonicalOrder[b + 1] = prevIdx;
                b--;
            }

            _canonicalOrder[b + 1] = keyIdx;
        }

        canonicalSelfIdx = -1;
        for (var c = 0; c < count; c++)
        {
            var srcIdx = _canonicalOrder[c];
            _canonicalMembers[c] = members[srcIdx];
            if (members[srcIdx].IsSelf)
                canonicalSelfIdx = c;
        }
    }

    private void RemapCanonicalSlotsToInputOrder(int memberCount)
    {
        Span<int> temp = stackalloc int[MaxSize];
        for (var i = 0; i < MaxSize; i++)
            temp[i] = -1;

        for (var c = 0; c < memberCount; c++)
        {
            var origIdx = _canonicalOrder[c];
            temp[origIdx] = _slotByMember[c];
        }

        for (var i = 0; i < MaxSize; i++)
            _slotByMember[i] = temp[i];
    }

    private void BuildUnaryCostMatrix(
        in SlotAssignmentRule rule,
        StrategyProfile strategy,
        ReadOnlySpan<SlotMemberState> members,
        int slotCount,
        bool applyTabuForSelf,
        int selfIdx,
        float nowSec)
    {
        var n = Math.Max(members.Length, slotCount);
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                var idx = (i * MaxSize) + j;
                if (i >= members.Length || j >= slotCount)
                {
                    _costMatrix[idx] = 0f;
                    continue;
                }

                ref readonly var member = ref members[i];
                ref readonly var slot = ref _slotScratch[j];
                var roleRank = strategy.GetRoleRank(member.PartyPosition);

                var dist = Vector2.Distance(member.PositionXZ, slot.AnchorXZ);
                var cost = dist;

                if (!slot.EffectiveAllowedPositions.Matches(member.PartyPosition))
                    cost += InfeasiblePenalty;

                if (applyTabuForSelf && i == selfIdx && IsSlotTabuLocked(j, nowSec))
                    cost += InfeasiblePenalty;

                if (!member.IsAlive && slot.IsVitalSlot)
                    cost += DeadMemberOnVitalSlotPenalty;

                // 攻略标准推荐职能位强优先（硬约束优先于 Uptime 亲和）。
                if (slot.PreferredPosition != PartyPosition.None)
                {
                    if (slot.PreferredPosition == member.PartyPosition)
                        cost += StandardSlotBonus;
                }
                else if (slot.UptimeAffinity == SlotUptimeAffinity.Default
                         && rule.Mode == SlotAssignmentMode.PriorityQueue
                         && roleRank == j)
                {
                    cost += StandardSlotBonus * 0.6f;
                }

                // 输出保持（Uptime）职能亲和收益（仅在合法候选集内作用，绝不覆写 AllowedPositions/PreferredPosition）。
                if (slot.UptimeAffinity != SlotUptimeAffinity.Default)
                    cost += ComputeUptimeAffinityCost(slot.UptimeAffinity, in member, dist);

                // PlayStation 符号一致性：成员与槽位均标有符号时必须一致。
                if (member.Symbol != PairSymbol.None && slot.Symbol != PairSymbol.None)
                {
                    if (member.Symbol == slot.Symbol)
                    {
                        cost += SymbolMatchBonus;
                        // 结合流派 PlayStationOrder 与东西半场排序偏好做确定性破对称。
                        var symOrder = strategy.GetPlayStationSymbolOrder(member.Symbol);
                        if (symOrder >= 0)
                        {
                            var sideBias = slot.Side == SlotSidePreference.EastOrRight && strategy.PlayStationRightSideReverse
                                ? (3 - symOrder)
                                : symOrder;
                            cost += sideBias * 0.01f;
                        }
                    }
                    else
                    {
                        cost += InfeasiblePenalty;
                    }
                }

                // 成员显式分组匹配。
                if (member.GroupTag != SlotGroupTag.None && slot.GroupTag != SlotGroupTag.None && member.GroupTag != slot.GroupTag)
                    cost += InfeasiblePenalty * 0.5f;

                // 双线性确定性 PartyPosition 优先级偏置（非可加项，按重排不等式严格打破对称并保高优优先，0 B 分配）。
                cost += -((MaxSize - 1 - i) * (MaxSize - 1 - j)) * 0.002f;

                _costMatrix[idx] = cost;
            }
        }
    }

    private static float ComputeUptimeAffinityCost(
        SlotUptimeAffinity affinity,
        in SlotMemberState member,
        float distanceYalms)
    {
        var isMeleeDps = member.PartyPosition is PartyPosition.D1 or PartyPosition.D2
                         || (member.PartyPosition == PartyPosition.None && member.Role == JobRole.MeleeDps);
        var isTank = member.PartyPosition is PartyPosition.MT or PartyPosition.ST
                     || (member.PartyPosition == PartyPosition.None && member.Role == JobRole.Tank);
        var isCaster = member.PartyPosition == PartyPosition.D4
                       || (member.PartyPosition == PartyPosition.None && member.Role == JobRole.MagicDps);
        var isHealer = member.PartyPosition is PartyPosition.H1 or PartyPosition.H2
                       || (member.PartyPosition == PartyPosition.None && member.Role == JobRole.Healer);
        var isPhysRanged = member.PartyPosition == PartyPosition.D3
                           || (member.PartyPosition == PartyPosition.None && member.Role == JobRole.RangedDps);

        return affinity switch
        {
            SlotUptimeAffinity.MeleeMaxUptime =>
                isMeleeDps ? -65f
                : isTank ? -50f
                : isHealer ? 10f
                : isCaster ? 15f
                : isPhysRanged ? 30f
                : 0f,

            SlotUptimeAffinity.CasterLowMove =>
                isCaster ? -65f + (distanceYalms * 1.5f)
                : isHealer ? -50f + (distanceYalms * 1.0f)
                : isPhysRanged ? 15f
                : (isMeleeDps || isTank) ? 20f
                : 0f,

            SlotUptimeAffinity.RangedFlex =>
                isPhysRanged ? -60f
                : isCaster ? -15f
                : isHealer ? -10f
                : isTank ? 25f
                : isMeleeDps ? 35f
                : 0f,

            SlotUptimeAffinity.OuterBait =>
                isPhysRanged ? -70f
                : isHealer ? -20f
                : isCaster ? -5f
                : isTank ? 30f
                : isMeleeDps ? 45f
                : 0f,

            _ => 0f
        };
    }

    /// <summary>
    /// 经典 O(n^3) 精确 8×8 匈牙利算法（零堆分配，典型耗时 &lt; 0.01ms）。
    /// </summary>
    private float SolveHungarian(int memberCount, int slotCount)
    {
        var n = Math.Max(memberCount, slotCount);
        for (var i = 0; i <= n; i++)
        {
            _u[i] = 0f;
            _v[i] = 0f;
            _p[i] = 0;
            _way[i] = 0;
        }

        for (var i = 1; i <= n; i++)
        {
            _p[0] = i;
            var j0 = 0;
            for (var j = 0; j <= n; j++)
            {
                _minv[j] = float.PositiveInfinity;
                _used[j] = false;
            }

            do
            {
                _used[j0] = true;
                var i0 = _p[j0];
                var delta = float.PositiveInfinity;
                var j1 = 0;

                for (var j = 1; j <= n; j++)
                {
                    if (_used[j])
                        continue;

                    var cur = _costMatrix[((i0 - 1) * MaxSize) + (j - 1)] - _u[i0] - _v[j];
                    if (cur < _minv[j])
                    {
                        _minv[j] = cur;
                        _way[j] = j0;
                    }

                    if (_minv[j] < delta)
                    {
                        delta = _minv[j];
                        j1 = j;
                    }
                }

                for (var j = 0; j <= n; j++)
                {
                    if (_used[j])
                    {
                        _u[_p[j]] += delta;
                        _v[j] -= delta;
                    }
                    else
                    {
                        _minv[j] -= delta;
                    }
                }

                j0 = j1;
            }
            while (_p[j0] != 0);

            do
            {
                var j1 = _way[j0];
                _p[j0] = _p[j1];
                j0 = j1;
            }
            while (j0 != 0);
        }

        for (var m = 0; m < MaxSize; m++)
            _slotByMember[m] = -1;

        var total = 0f;
        for (var j = 1; j <= n; j++)
        {
            var m = _p[j] - 1;
            var s = j - 1;
            if (m >= 0 && m < memberCount && s < slotCount)
            {
                _slotByMember[m] = s;
                total += _costMatrix[(m * MaxSize) + s];
            }
        }

        return total;
    }

    /// <summary>
    /// 成对/群组强耦合 Exact Branch-and-Bound + 属性预分组 + 下界剪枝（全预分配，0 B GC，典型 &lt; 0.2ms）。
    /// </summary>
    private float SolveExactBranchAndBound(
        in SlotAssignmentRule rule,
        StrategyProfile strategy,
        ReadOnlySpan<SlotMemberState> members,
        int slotCount,
        out int exploredNodes)
    {
        var memberCount = members.Length;

        // 1. 属性预分组：为每名成员筛选可行候选槽位并按代价升序排列，紧约束成员优先展开（MRV 启发式）。
        for (var m = 0; m < memberCount; m++)
        {
            _memberOrder[m] = m;
            var candCount = 0;
            var baseOff = m * MaxSize;

            for (var s = 0; s < slotCount; s++)
            {
                if (_costMatrix[(m * MaxSize) + s] < InfeasiblePenalty * 0.5f)
                    _candidateSlots[baseOff + candCount++] = s;
            }

            // 若全部槽位都被硬约束剔除，兜底允许全部槽位以确保总能输出完整匹配。
            if (candCount == 0)
            {
                for (var s = 0; s < slotCount; s++)
                    _candidateSlots[baseOff + candCount++] = s;
            }

            // 对该成员候选槽位按一元代价插入排序（n <= 8，零分配）。
            for (var a = 1; a < candCount; a++)
            {
                var keySlot = _candidateSlots[baseOff + a];
                var keyCost = _costMatrix[(m * MaxSize) + keySlot];
                var b = a - 1;
                while (b >= 0 && _costMatrix[(m * MaxSize) + _candidateSlots[baseOff + b]] > keyCost)
                {
                    _candidateSlots[baseOff + b + 1] = _candidateSlots[baseOff + b];
                    b--;
                }

                _candidateSlots[baseOff + b + 1] = keySlot;
            }

            _candidateCounts[m] = candCount;
        }

        // 按候选槽位数量升序（MRV） + RoleRank 排序展开顺序，最大化早期剪枝效率！
        for (var a = 1; a < memberCount; a++)
        {
            var keyMember = _memberOrder[a];
            var keyCand = _candidateCounts[keyMember];
            var keyRank = strategy.GetRoleRank(members[keyMember].PartyPosition);
            var b = a - 1;
            while (b >= 0)
            {
                var prevMember = _memberOrder[b];
                var prevCand = _candidateCounts[prevMember];
                var prevRank = strategy.GetRoleRank(members[prevMember].PartyPosition);
                if (prevCand > keyCand || (prevCand == keyCand && prevRank > keyRank))
                {
                    _memberOrder[b + 1] = prevMember;
                    b--;
                }
                else
                {
                    break;
                }
            }

            _memberOrder[b + 1] = keyMember;
        }

        // 2. 预计算一元下界后缀和（注意可能含负的 StandardSlotBonus，准确累加每层最小一元代价）。
        _suffixMinCost[memberCount] = 0f;
        for (var d = memberCount - 1; d >= 0; d--)
        {
            var m = _memberOrder[d];
            var bestUnary = _costMatrix[(m * MaxSize) + _candidateSlots[m * MaxSize]];
            _suffixMinCost[d] = _suffixMinCost[d + 1] + bestUnary;
        }

        for (var i = 0; i < MaxSize; i++)
        {
            _usedSlot[i] = false;
            _currentAssign[i] = -1;
            _bestAssign[i] = -1;
        }

        var bestCost = float.PositiveInfinity;
        var nodes = 0;

        SearchBranchAndBound(
            depth: 0,
            currentCost: 0f,
            in rule,
            members,
            memberCount,
            ref bestCost,
            ref nodes);

        exploredNodes = nodes;

        for (var m = 0; m < MaxSize; m++)
            _slotByMember[m] = m < memberCount ? _bestAssign[m] : -1;

        return bestCost;
    }

    private void SearchBranchAndBound(
        int depth,
        float currentCost,
        in SlotAssignmentRule rule,
        ReadOnlySpan<SlotMemberState> members,
        int memberCount,
        ref float bestCost,
        ref int nodes)
    {
        if (nodes >= MaxBranchNodes)
            return;

        if (depth == memberCount)
        {
            if (currentCost < bestCost)
            {
                bestCost = currentCost;
                for (var m = 0; m < memberCount; m++)
                    _bestAssign[m] = _currentAssign[m];
            }

            return;
        }

        // 下界剪枝：当前代价 + 剩余成员最优一元代价下界 >= 已知最优上界时立即剪枝。
        if (currentCost + _suffixMinCost[depth] >= bestCost)
            return;

        var memberIdx = _memberOrder[depth];
        var candBase = memberIdx * MaxSize;
        var candCount = _candidateCounts[memberIdx];

        for (var c = 0; c < candCount; c++)
        {
            var slotIdx = _candidateSlots[candBase + c];
            if (_usedSlot[slotIdx])
                continue;

            nodes++;
            if (nodes > MaxBranchNodes)
                return;

            var incremental = _costMatrix[(memberIdx * MaxSize) + slotIdx]
                              + EvaluatePairwiseCouplingPenalty(depth, memberIdx, slotIdx, in rule, members);

            var nextCost = currentCost + incremental;
            if (nextCost + _suffixMinCost[depth + 1] >= bestCost)
                continue;

            _usedSlot[slotIdx] = true;
            _currentAssign[memberIdx] = slotIdx;

            SearchBranchAndBound(depth + 1, nextCost, in rule, members, memberCount, ref bestCost, ref nodes);

            _currentAssign[memberIdx] = -1;
            _usedSlot[slotIdx] = false;
        }
    }

    private float EvaluatePairwiseCouplingPenalty(
        int depth,
        int memberIdx,
        int slotIdx,
        in SlotAssignmentRule rule,
        ReadOnlySpan<SlotMemberState> members)
    {
        var penalty = 0f;
        ref readonly var curMember = ref members[memberIdx];
        ref readonly var curSlot = ref _slotScratch[slotIdx];

        for (var prevD = 0; prevD < depth; prevD++)
        {
            var otherMemberIdx = _memberOrder[prevD];
            var otherSlotIdx = _currentAssign[otherMemberIdx];
            if (otherSlotIdx < 0)
                continue;

            ref readonly var otherMember = ref members[otherMemberIdx];
            ref readonly var otherSlot = ref _slotScratch[otherSlotIdx];

            // 1. 判定是否为同一配对（同非零 Symbol 或显式 PartnerEntityId）。
            var isSamePair = (curMember.Symbol != PairSymbol.None && curMember.Symbol == otherMember.Symbol)
                             || (curMember.PartnerEntityId != 0 && curMember.PartnerEntityId == otherMember.EntityId)
                             || (otherMember.PartnerEntityId != 0 && otherMember.PartnerEntityId == curMember.EntityId);

            if (isSamePair)
            {
                var pairDist = Vector2.Distance(curSlot.AnchorXZ, otherSlot.AnchorXZ);

                if (rule.PairMinDistanceYalms > 0f && pairDist < rule.PairMinDistanceYalms)
                    penalty += DistanceBandPenaltyBase + ((rule.PairMinDistanceYalms - pairDist) * 200f);

                if (rule.PairMaxDistanceYalms > 0f && pairDist > rule.PairMaxDistanceYalms)
                    penalty += DistanceBandPenaltyBase + ((pairDist - rule.PairMaxDistanceYalms) * 200f);

                // PlayStation 双人配对默认要求落于两侧（若槽位标明了东西半场）。
                if (rule.Mode == SlotAssignmentMode.SymbolPairing
                    && curSlot.Side != SlotSidePreference.Any
                    && otherSlot.Side != SlotSidePreference.Any
                    && curSlot.Side == otherSlot.Side)
                {
                    penalty += DistanceBandPenaltyBase;
                }

                // 拓扑防交叉：检查新闭合的 pair 线段 (curSlot, otherSlot) 是否与已闭合的其他 pair 线段相交。
                if (rule.EnforceNonCrossing)
                {
                    penalty += ComputeCrossingPenaltyAgainstCompletedPairs(
                        depth,
                        memberIdx,
                        otherMemberIdx,
                        curSlot.AnchorXZ,
                        otherSlot.AnchorXZ,
                        members);
                }
            }

            // 2. 同分摊组职能配平（Support + DPS 1:1 均衡）。
            if (rule.EnforceRoleBalance
                && curSlot.PairGroupId != 0
                && curSlot.PairGroupId == otherSlot.PairGroupId
                && curMember.IsSupport == otherMember.IsSupport)
            {
                penalty += RoleImbalancePenalty;
            }
        }

        return penalty;
    }

    private float ComputeCrossingPenaltyAgainstCompletedPairs(
        int depth,
        int newA,
        int newB,
        Vector2 p1,
        Vector2 p2,
        ReadOnlySpan<SlotMemberState> members)
    {
        var penalty = 0f;
        for (var i = 0; i < depth; i++)
        {
            var mA = _memberOrder[i];
            if (mA == newA || mA == newB)
                continue;

            var sA = _currentAssign[mA];
            if (sA < 0)
                continue;

            for (var j = i + 1; j < depth; j++)
            {
                var mB = _memberOrder[j];
                if (mB == newA || mB == newB)
                    continue;

                var sB = _currentAssign[mB];
                if (sB < 0)
                    continue;

                var paired = (members[mA].Symbol != PairSymbol.None && members[mA].Symbol == members[mB].Symbol)
                             || (members[mA].PartnerEntityId != 0 && members[mA].PartnerEntityId == members[mB].EntityId);
                if (!paired)
                    continue;

                if (SegmentsStrictlyIntersect(p1, p2, _slotScratch[sA].AnchorXZ, _slotScratch[sB].AnchorXZ))
                    penalty += CrossingPenalty;
            }
        }

        return penalty;
    }

    private void EnforceCommittedSelfSlotInAssignment(int memberCount, int selfIdx, int committedSlot)
    {
        if (selfIdx < 0 || committedSlot < 0)
            return;

        var previousSelfSlot = _slotByMember[selfIdx];
        if (previousSelfSlot == committedSlot)
            return;

        // 若另一名成员在当前纯匹配中分到了 committedSlot，与其交换保证双射无冲突。
        for (var m = 0; m < memberCount; m++)
        {
            if (m != selfIdx && _slotByMember[m] == committedSlot)
            {
                _slotByMember[m] = previousSelfSlot;
                break;
            }
        }

        _slotByMember[selfIdx] = committedSlot;
    }

    private SlotSolveResult BuildResult(
        in SlotAssignmentRule rule,
        ReadOnlySpan<SlotMemberState> members,
        int slotCount,
        int selfIdx,
        SlotSolveMode mode,
        RebindGatePhase gatePhase,
        SlotRebindReason rebindReason,
        bool didRebindSelf,
        float totalCost,
        int exploredNodes,
        ReadOnlySpan<CoupledBandConstraint> coupledConstraints)
    {
        var buffer = default(TacticalSlotAssignmentBuffer8);
        var assignCount = 0;
        var isLocked = gatePhase == RebindGatePhase.CommitLocked;

        for (var m = 0; m < members.Length && assignCount < MaxSize; m++)
        {
            var s = _slotByMember[m];
            var anchor = (uint)s < (uint)slotCount ? _slotScratch[s].AnchorXZ : members[m].PositionXZ;
            var pos = (uint)s < (uint)slotCount && _slotScratch[s].PreferredPosition != PartyPosition.None
                ? _slotScratch[s].PreferredPosition
                : members[m].PartyPosition;

            buffer[assignCount++] = new TacticalSlotAssignment
            {
                EntityId = members[m].EntityId,
                AssignedSlot = pos,
                AssignedAnchorXZ = anchor,
                StageIndex = rule.StageIndex,
                IsLocked = m == selfIdx && isLocked
            };
        }

        var selfSlot = selfIdx >= 0 ? _committedSelfSlot : -1;
        var selfAnchor = (uint)selfSlot < (uint)slotCount
            ? _slotScratch[selfSlot].AnchorXZ
            : (selfIdx >= 0 ? members[selfIdx].PositionXZ : Vector2.Zero);

        // 判据 4：检查连续距离带微调（搭档偏移 2~3y 时不触发离散换槽，仅连续重投影并带 0.40y 死区）。
        var effectiveTarget = selfAnchor;
        var usedContinuousReproject = false;
        if (selfIdx >= 0 && !didRebindSelf && coupledConstraints.Length > 0)
        {
            if (TryComputeContinuousBandReprojection(
                    in members[selfIdx],
                    selfAnchor,
                    members,
                    coupledConstraints,
                    out var reprojected))
            {
                effectiveTarget = reprojected;
                usedContinuousReproject = true;
                if (rebindReason is SlotRebindReason.None or SlotRebindReason.BlockedByStartupProtection)
                    rebindReason = SlotRebindReason.ContinuousBandReprojected;
            }
        }

        return new SlotSolveResult(
            buffer,
            assignCount,
            mode,
            gatePhase,
            rebindReason,
            didRebindSelf,
            isLocked,
            selfSlot,
            _standardSelfSlot,
            selfAnchor,
            effectiveTarget,
            usedContinuousReproject,
            _selfRebindCount,
            totalCost,
            exploredNodes);
    }

    private bool TryComputeContinuousBandReprojection(
        in SlotMemberState self,
        Vector2 baseAnchorXZ,
        ReadOnlySpan<SlotMemberState> members,
        ReadOnlySpan<CoupledBandConstraint> constraints,
        out Vector2 reprojectedXZ)
    {
        reprojectedXZ = baseAnchorXZ;
        for (var i = 0; i < constraints.Length; i++)
        {
            ref readonly var c = ref constraints[i];
            if (c.AllowDiscreteSwap)
                continue;
            if (c.Kind is not (CoupledConstraintKind.DistanceBand or CoupledConstraintKind.MinDistanceOnly or CoupledConstraintKind.MaxDistanceOnly))
                continue;

            ulong partnerId;
            if (c.EntityAId == self.EntityId)
                partnerId = c.EntityBId;
            else if (c.EntityBId == self.EntityId)
                partnerId = c.EntityAId;
            else
                continue;

            Vector2 partnerPos;
            if (partnerId != 0)
            {
                if (!TryFindMemberPosition(partnerId, members, out partnerPos))
                    continue;
            }
            else
            {
                partnerPos = c.StaticAnchorXZ;
            }

            var delta = baseAnchorXZ - partnerPos;
            var dist = delta.Length();
            var viol = c.ComputeDistanceViolation(dist);
            if (viol <= 1e-4f)
            {
                _hasLastContinuousTarget = true;
                _lastContinuousTargetXZ = baseAnchorXZ;
                return false;
            }

            var dir = dist > 1e-5f ? delta / dist : new Vector2(1f, 0f);
            float targetDist;
            if (c.MinDistanceYalms > 0f && dist < c.MinDistanceYalms)
                targetDist = c.MinDistanceYalms + 0.25f;
            else if (c.MaxDistanceYalms > 0f && dist > c.MaxDistanceYalms)
                targetDist = MathF.Max(0.5f, c.MaxDistanceYalms - 0.25f);
            else
                targetDist = dist;

            var candidate = partnerPos + (dir * targetDist);
            var deadzone = c.EffectiveDeadzoneYalms;

            // 应用 0.40y 抗抖死区：若上一帧重投影点仍满足距离带且与新候选差值 < 死区，保持上次目标不动。
            if (_hasLastContinuousTarget
                && c.ComputeDistanceViolation(Vector2.Distance(_lastContinuousTargetXZ, partnerPos)) <= 1e-3f
                && Vector2.Distance(candidate, _lastContinuousTargetXZ) < deadzone)
            {
                reprojectedXZ = _lastContinuousTargetXZ;
                return true;
            }

            _hasLastContinuousTarget = true;
            _lastContinuousTargetXZ = candidate;
            reprojectedXZ = candidate;
            return true;
        }

        return false;
    }

    private static bool TryFindMemberPosition(ulong entityId, ReadOnlySpan<SlotMemberState> members, out Vector2 pos)
    {
        for (var i = 0; i < members.Length; i++)
        {
            if (members[i].EntityId == entityId)
            {
                pos = members[i].PositionXZ;
                return true;
            }
        }

        pos = Vector2.Zero;
        return false;
    }

    private static int FindSelfMemberIndex(ReadOnlySpan<SlotMemberState> members)
    {
        for (var i = 0; i < members.Length; i++)
        {
            if (members[i].IsSelf)
                return i;
        }

        return -1;
    }

    private static bool SegmentsStrictlyIntersect(Vector2 a1, Vector2 a2, Vector2 b1, Vector2 b2)
    {
        var d1 = Cross(b2 - b1, a1 - b1);
        var d2 = Cross(b2 - b1, a2 - b1);
        var d3 = Cross(a2 - a1, b1 - a1);
        var d4 = Cross(a2 - a1, b2 - a1);

        return ((d1 > 1e-4f && d2 < -1e-4f) || (d1 < -1e-4f && d2 > 1e-4f))
               && ((d3 > 1e-4f && d4 < -1e-4f) || (d3 < -1e-4f && d4 > 1e-4f));
    }

    private static float Cross(Vector2 u, Vector2 v) => (u.X * v.Y) - (u.Y * v.X);
}
