using System.Numerics;

namespace AEAssist4.Trust;

/// <summary>
/// 单阶段解析关键帧候选结构点（纯值类型，位于预分配固定池中）。
/// </summary>
public struct StageCandidate
{
    /// <summary>候选安全点世界坐标（X, Z）。</summary>
    public Vector2 PositionXZ;

    /// <summary>该点在阶段快照时刻的精确 1-Lipschitz 安全净空（正值 = 安全，负值 = 危险）。</summary>
    public float ClearanceSdf;

    /// <summary>阶段局部静态代价（含锚点偏离、目标偏好与贴边软罚）。</summary>
    public float StageCost;

    /// <summary>该点对应的推荐锁定朝向弧度（如强移或凝视背对）。</summary>
    public float LockedFacingRad;

    /// <summary>是否需要锁定角色朝向。</summary>
    public bool HasLockedFacing;

    /// <summary>经 Step B 反向可达剪枝后是否仍然存活（未落入下步必死死胡同）。</summary>
    public bool IsBackwardReachable;

    /// <summary>是否满足最低几何安全门限（<c>ClearanceSdf &gt;= MinUsableSdf</c>）。</summary>
    public bool IsGeometricallySafe;

    /// <summary>来源分类标记（0=锚点/先验，1=解析交点，2=窄缝中轴，3=Chebyshev 爬山峰值，4=下阶段前沿，5=Minimax 折中，6=复合逆像）。</summary>
    public byte KindTag;

    /// <summary>用于破对称 100% 比特级确定性的规范量化排序键。</summary>
    public long CanonicalKey;
}

/// <summary>
/// 多阶段前向 DAG DP 携疾跑离散状态编码。
/// </summary>
public enum SprintDpState : byte
{
    /// <summary>疾跑冷却就绪可用。</summary>
    Ready = 0,

    /// <summary>疾跑 Buff 正在生效中（携带到期时刻 <c>SprintEndSec</c>）。</summary>
    Active = 1,

    /// <summary>疾跑处于 60s 冷却中（携带就绪时刻 <c>SprintReadySec</c>）。</summary>
    OnCooldown = 2
}

/// <summary>
/// 多阶段前向 DAG DP 状态转移条目（按 <c>(stage, candidate, sprintState)</c> 索引，零堆分配）。
/// </summary>
public struct StageDpEntry
{
    /// <summary>当前条目所属求解代数（懒清零校验）。</summary>
    public uint Generation;

    /// <summary>该状态是否可达有效。</summary>
    public bool Valid;

    /// <summary>累计最小总代价。</summary>
    public float TotalCost;

    /// <summary>预计到达本阶段该候选点的逻辑时刻（秒）。</summary>
    public float ArriveAtSec;

    /// <summary>若疾跑处于激活态，对应的 Buff 到期时刻（秒）。</summary>
    public float SprintEndSec;

    /// <summary>若疾跑处于冷却态，对应的重新就绪时刻（秒）。</summary>
    public float SprintReadySec;

    /// <summary>上一阶段最优前驱候选点索引（第 0 阶段为 -1）。</summary>
    public short PrevCandidateIndex;

    /// <summary>上一阶段最优前驱疾跑状态。</summary>
    public byte PrevSprintState;

    /// <summary>本步转移是否触发了疾跑。</summary>
    public bool TriggeredSprintHere;

    /// <summary>本步转移使用的职业位移技能下标（-1 表示步行/疾跑）。</summary>
    public sbyte UsedMobilitySkillIndex;

    /// <summary>本步转移是否需要锁定强移朝向。</summary>
    public bool HasTransitionFacingLock;

    /// <summary>本步强移锁定朝向弧度。</summary>
    public float TransitionFacingRad;
}

/// <summary>
/// 两级封顶网格（全场 1.0y + 局部窄缝 0.33y）的单个时空栅格单元。
/// 采用 <see cref="UInt128"/> 128-bit 位图（<c>0.125s/bit</c> 覆盖 <c>16.0s</c>），彻底消除四叉树退化爆内存。
/// </summary>
public struct TwoLevelGridCell
{
    /// <summary>懒清零代数标记。</summary>
    public uint Generation;

    /// <summary>128-bit 时空安全位图（每 bit = 0.125s，共覆盖 16.0s；1 = 安全，0 = 被单原语完全覆盖）。</summary>
    public UInt128 SafeTimeMask;

    /// <summary>与本单元相交的 64 原语位图（供宽相剔除与懒惰 CCD 筛选）。</summary>
    public ulong HazardMask;

    /// <summary>本单元是否与合法可行走场地相交。</summary>
    public bool IsWalkable;

    /// <summary>是否存在部分覆盖或多原语联合窄缝（保留乐观可通，交由懒惰精确 CCD 校验）。</summary>
    public bool IsAmbiguous;

    /// <summary>是否已将 <see cref="SafeTimeMask"/> 压缩为连续安全区间。</summary>
    public bool IntervalsBuilt;

    /// <summary>压缩后的连续安全区间数（上限 <see cref="AsyncSolverArena.MaxIntervalsPerCell"/>）。</summary>
    public byte IntervalCount;
}

/// <summary>
/// 128-bit 两级网格 SIPP 状态节点，代表 <c>(UnifiedCellIndex, IntervalId)</c>。
/// </summary>
public struct PlannerSippNode
{
    /// <summary>所属 SIPP 搜索代数。</summary>
    public uint SearchGeneration;

    /// <summary>统一单元格编号（<c>0..1599</c> 为 Level 0 粗格，<c>1600..2623</c> 为 Level 1 局部 0.33y 细格）。</summary>
    public int UnifiedCellIndex;

    /// <summary>该单元格内的连续安全区间编号（255 表示起点脱困态）。</summary>
    public byte IntervalId;

    /// <summary>最早合法进入该区间的逻辑时刻（秒）。</summary>
    public float ArrivalTimeSec;

    /// <summary>离开父节点启动位移的逻辑时刻（秒；大于父节点到达时刻表示原地等待）。</summary>
    public float DepartFromParentSec;

    /// <summary>累计真实代价 g。</summary>
    public float GCost;

    /// <summary>启发估计总代价 f = g + h。</summary>
    public float FCost;

    /// <summary>父节点在 <see cref="AsyncSolverArena.SippNodes"/> 中的下标（-1 为起点）。</summary>
    public int ParentNodeIndex;

    /// <summary>用于到达本节点的职业位移技能索引（-1 表示常规步行/疾跑）。</summary>
    public sbyte MobilitySkillIndex;

    /// <summary>节点是否已闭合出堆。</summary>
    public bool Closed;
}

/// <summary>
/// 后台单线程独占预分配求解工作区（通过单调 <see cref="SolveGeneration"/> / <see cref="GridGeneration"/> / <see cref="SearchGeneration"/>
/// 懒清零，稳态热路径严格 0 B 堆分配，固定容量上界杜绝内存爆炸）。
/// </summary>
public sealed class AsyncSolverArena
{
    /// <summary>最大耦合阶段数。</summary>
    public const int MaxStages = MultiStagePlanProblem.MaxStages;

    /// <summary>每阶段最大关键帧候选点数。</summary>
    public const int MaxCandidatesPerStage = 32;

    /// <summary>全阶段候选点总池容量（8 × 32 = 256）。</summary>
    public const int TotalCandidateCapacity = MaxStages * MaxCandidatesPerStage;

    /// <summary>DAG DP 疾跑离散状态数（Ready / Active / OnCooldown）。</summary>
    public const int SprintStateCount = 3;

    /// <summary>DAG DP 状态总表容量（8 × 32 × 3 = 768）。</summary>
    public const int TotalDpStateCapacity = TotalCandidateCapacity * SprintStateCount;

    /// <summary>Level 0 全场粗网格边长（40 × 40 = 1600 格，基准步长 1.0y）。</summary>
    public const int CoarseGridDim = 40;

    /// <summary>Level 0 全场粗网格封顶容量（1600 格）。</summary>
    public const int CoarseGridCapacity = CoarseGridDim * CoarseGridDim;

    /// <summary>Level 0 基准步长（yalms）。</summary>
    public const float CoarseBaseResolutionYalms = 1.0f;

    /// <summary>Level 1 局部细网格边长（32 × 32 = 1024 格，基准步长 0.333y）。</summary>
    public const int FineGridDim = 32;

    /// <summary>Level 1 局部细网格封顶容量（1024 格）。</summary>
    public const int FineGridCapacity = FineGridDim * FineGridDim;

    /// <summary>Level 1 精细步长（yalms，约 0.33y）。</summary>
    public const float FineResolutionYalms = 1.0f / 3.0f;

    /// <summary>两级封顶网格总单元容量（1600 + 1024 = 2624 格，绝不爆内存）。</summary>
    public const int TotalGridCapacity = CoarseGridCapacity + FineGridCapacity;

    /// <summary>128-bit 时空安全位图位数。</summary>
    public const int TimeBitmapBits = 128;

    /// <summary>128-bit 位图单 bit 时间步长（0.125s × 128 = 16.0s）。</summary>
    public const float TimeBitStepSec = 0.125f;

    /// <summary>单段 SIPP 128-bit 位图最大覆盖时长（秒）。</summary>
    public const float SippHorizonSec = TimeBitmapBits * TimeBitStepSec;

    /// <summary>单格最大压缩连续安全区间数。</summary>
    public const int MaxIntervalsPerCell = 8;

    /// <summary>SIPP 节点池与开放堆硬上限（4096 节点）。</summary>
    public const int MaxSippNodes = 4096;

    /// <summary>单次过渡走廊最大航点数。</summary>
    public const int MaxCorridorLength = 256;

    /// <summary>单阶段抽取过程中的原始种子缓冲容量。</summary>
    public const int MaxSeedCapacity = 160;

    /// <summary>每阶段关键帧候选点池（8 × 32 = 256 点）。</summary>
    public readonly StageCandidate[] Candidates = new StageCandidate[TotalCandidateCapacity];

    /// <summary>各阶段有效候选点计数。</summary>
    public readonly int[] StageCandidateCounts = new int[MaxStages];

    /// <summary>各阶段抽取过程中缓存的活跃原语下标列表（8 × 64）。</summary>
    internal readonly int[] StageHazardIndices = new int[MaxStages * MultiStagePlanProblem.MaxHazards];

    /// <summary>各阶段有效活跃原语计数。</summary>
    internal readonly int[] StageHazardCounts = new int[MaxStages];

    /// <summary>前向 DAG DP 携疾跑状态表（8 × 32 × 3 = 768 项）。</summary>
    internal readonly StageDpEntry[] DpTable = new StageDpEntry[TotalDpStateCapacity];

    /// <summary>全局最优多阶段锚点链结果缓冲。</summary>
    public readonly Vector2[] OptimalAnchors = new Vector2[MaxStages];

    /// <summary>全局最优多阶段选中的候选点索引。</summary>
    public readonly int[] OptimalCandidateIndices = new int[MaxStages];

    /// <summary>全局最优多阶段各阶段预计到达时刻（秒）。</summary>
    public readonly float[] OptimalStageArriveSec = new float[MaxStages];

    /// <summary>全局最优多阶段各阶段是否在进入前触发疾跑。</summary>
    public readonly bool[] OptimalStageTriggerSprint = new bool[MaxStages];

    /// <summary>全局最优多阶段各阶段使用的职业位移技能下标（-1 为步行/疾跑）。</summary>
    public readonly sbyte[] OptimalStageMobilityIndex = new sbyte[MaxStages];

    /// <summary>全局最优多阶段各阶段过渡期是否含锁定朝向。</summary>
    public readonly bool[] OptimalStageHasFacingLock = new bool[MaxStages];

    /// <summary>全局最优多阶段各阶段锁定朝向弧度。</summary>
    public readonly float[] OptimalStageFacingRad = new float[MaxStages];

    /// <summary>两级封顶网格单元池（0..1599 为 Level 0 粗格，1600..2623 为 Level 1 局部细格）。</summary>
    internal readonly TwoLevelGridCell[] GridCells = new TwoLevelGridCell[TotalGridCapacity];

    /// <summary>压缩连续安全区间池。</summary>
    internal readonly SafeInterval[] CellIntervals = new SafeInterval[TotalGridCapacity * MaxIntervalsPerCell];

    /// <summary>SIPP 状态节点池（上限 4096）。</summary>
    internal readonly PlannerSippNode[] SippNodes = new PlannerSippNode[MaxSippNodes];

    /// <summary>单元格区间到当前搜索 SIPP 节点下标的 O(1) 映射表。</summary>
    internal readonly int[] CellIntervalNodeIndex = new int[TotalGridCapacity * MaxIntervalsPerCell];

    /// <summary>映射表对应的懒清零代数。</summary>
    internal readonly uint[] CellIntervalNodeGen = new uint[TotalGridCapacity * MaxIntervalsPerCell];

    /// <summary>SIPP 二叉最小堆缓冲。</summary>
    internal readonly OpenHeapEntry[] OpenHeap = new OpenHeapEntry[MaxSippNodes];

    /// <summary>过渡走廊重建临时缓冲。</summary>
    internal readonly Vector2[] CorridorPoints = new Vector2[MaxCorridorLength];

    /// <summary>过渡走廊各航点到达时刻缓冲。</summary>
    internal readonly float[] CorridorArriveSec = new float[MaxCorridorLength];

    /// <summary>过渡走廊各航点离开时刻缓冲。</summary>
    internal readonly float[] CorridorDepartSec = new float[MaxCorridorLength];

    /// <summary>过渡走廊各段位移技能索引缓冲。</summary>
    internal readonly sbyte[] CorridorMobilityIdx = new sbyte[MaxCorridorLength];

    /// <summary>关键帧抽取临时种子缓冲。</summary>
    internal readonly Vector2[] TempSeeds = new Vector2[MaxSeedCapacity];

    /// <summary>关键帧抽取临时候选点缓冲。</summary>
    internal readonly StageCandidate[] TempCandidates = new StageCandidate[MaxSeedCapacity];

    /// <summary>轨迹段组装临时缓冲。</summary>
    internal readonly TrajectorySegment[] TempSegments = new TrajectorySegment[CommittedTrajectoryPlan.MaxSegments * 2];

    /// <summary>当前求解总代数（用于 DP 表懒清零）。</summary>
    public uint SolveGeneration { get; private set; }

    /// <summary>当前两级网格光栅化代数（用于 2624 格懒清零）。</summary>
    public uint GridGeneration { get; private set; }

    /// <summary>当前 SIPP 搜索代数（用于 4096 节点映射懒清零）。</summary>
    public uint SearchGeneration { get; private set; }

    /// <summary>Level 0 粗网格当前实际列数（≤ 40）。</summary>
    public int CoarseCols { get; internal set; }

    /// <summary>Level 0 粗网格当前实际行数（≤ 40）。</summary>
    public int CoarseRows { get; internal set; }

    /// <summary>Level 0 粗网格左下角世界原点（X, Z）。</summary>
    public Vector2 CoarseOriginXZ { get; internal set; }

    /// <summary>Level 0 粗网格实际步长（≥ 1.0y）。</summary>
    public float CoarseResolution { get; internal set; }

    /// <summary>Level 1 局部细网格是否已启用。</summary>
    public bool FineGridActive { get; internal set; }

    /// <summary>Level 1 局部细网格当前实际列数（≤ 32）。</summary>
    public int FineCols { get; internal set; }

    /// <summary>Level 1 局部细网格当前实际行数（≤ 32）。</summary>
    public int FineRows { get; internal set; }

    /// <summary>Level 1 局部细网格左下角世界原点（X, Z）。</summary>
    public Vector2 FineOriginXZ { get; internal set; }

    /// <summary>Level 1 局部细网格实际步长（0.333y）。</summary>
    public float FineResolution { get; internal set; }

    /// <summary>当前 SIPP 位图基准起算时刻（秒）。</summary>
    public float GridBaseTimeSec { get; internal set; }

    /// <summary>开放堆当前元素数。</summary>
    internal int OpenHeapCount { get; set; }

    /// <summary>当前已分配 SIPP 节点数。</summary>
    internal int SippNodeCount { get; set; }

    /// <summary>本轮求解累计评估的关键帧候选点数（诊断指标）。</summary>
    public int TotalEvaluatedCandidates { get; internal set; }

    /// <summary>本轮求解累计展开的 SIPP 节点数（诊断指标）。</summary>
    public int TotalExpandedSippNodes { get; internal set; }

    /// <summary>本轮求解对动态连线/旋转射线执行的懒惰精确 CCD 边校验次数（诊断指标）。</summary>
    public int TotalLazyCcdEvaluations { get; internal set; }

    /// <summary>本轮求解被 Step B 反向可达剪枝剔除的死胡同候选点总数（诊断指标）。</summary>
    public int TotalPrunedDeadEndCandidates { get; internal set; }

    /// <summary>推进一轮多阶段求解代数（O(1) 懒清零，稳态 0 B 堆分配）。</summary>
    public void BeginSolve()
    {
        if (SolveGeneration == uint.MaxValue)
        {
            Array.Clear(DpTable);
            SolveGeneration = 0;
        }

        SolveGeneration++;
        for (var i = 0; i < MaxStages; i++)
        {
            StageCandidateCounts[i] = 0;
            StageHazardCounts[i] = 0;
            OptimalCandidateIndices[i] = -1;
            OptimalStageTriggerSprint[i] = false;
            OptimalStageMobilityIndex[i] = -1;
            OptimalStageHasFacingLock[i] = false;
            OptimalStageFacingRad[i] = 0f;
            OptimalStageArriveSec[i] = 0f;
        }

        TotalEvaluatedCandidates = 0;
        TotalExpandedSippNodes = 0;
        TotalLazyCcdEvaluations = 0;
        TotalPrunedDeadEndCandidates = 0;
    }

    /// <summary>推进一次两级封顶网格代数（懒清零，不触碰未访问单元）。</summary>
    internal void BeginGridBuild(float baseTimeSec)
    {
        if (GridGeneration == uint.MaxValue)
        {
            Array.Clear(GridCells);
            GridGeneration = 0;
        }

        GridGeneration++;
        GridBaseTimeSec = baseTimeSec;
        FineGridActive = false;
    }

    /// <summary>推进一次 SIPP 搜索代数（保留网格光栅化结果，仅重置节点与堆）。</summary>
    internal void BeginSippSearch()
    {
        if (SearchGeneration == uint.MaxValue)
        {
            Array.Clear(CellIntervalNodeGen);
            SearchGeneration = 0;
        }

        SearchGeneration++;
        OpenHeapCount = 0;
        SippNodeCount = 0;
    }

    /// <summary>获取阶段候选点在平铺池中的基址。</summary>
    public static int StageCandidateBase(int stageIndex) => stageIndex * MaxCandidatesPerStage;

    /// <summary>获取 DAG DP 条目在平铺表中的下标。</summary>
    public static int DpIndex(int stageIndex, int candidateIndex, int sprintState) =>
        (((stageIndex * MaxCandidatesPerStage) + candidateIndex) * SprintStateCount) + sprintState;

    /// <summary>将统一格编号还原为世界中心坐标（X, Z）。</summary>
    internal Vector2 GetCellCenterXZ(int unifiedCellIndex)
    {
        if (unifiedCellIndex < CoarseGridCapacity)
        {
            var r = unifiedCellIndex / CoarseCols;
            var c = unifiedCellIndex - (r * CoarseCols);
            return CoarseOriginXZ + new Vector2((c + 0.5f) * CoarseResolution, (r + 0.5f) * CoarseResolution);
        }

        var fineLocal = unifiedCellIndex - CoarseGridCapacity;
        var fr = fineLocal / FineCols;
        var fc = fineLocal - (fr * FineCols);
        return FineOriginXZ + new Vector2((fc + 0.5f) * FineResolution, (fr + 0.5f) * FineResolution);
    }

    /// <summary>尝试将世界坐标映射到 Level 0 粗格统一编号。</summary>
    internal bool TryWorldToCoarseCell(Vector2 posXZ, out int unifiedCellIndex)
    {
        var c = (int)MathF.Floor((posXZ.X - CoarseOriginXZ.X) / CoarseResolution);
        var r = (int)MathF.Floor((posXZ.Y - CoarseOriginXZ.Y) / CoarseResolution);
        if (c < 0 || c >= CoarseCols || r < 0 || r >= CoarseRows)
        {
            unifiedCellIndex = -1;
            return false;
        }

        unifiedCellIndex = (r * CoarseCols) + c;
        return true;
    }

    /// <summary>尝试将世界坐标映射到 Level 1 局部 0.33y 细格统一编号。</summary>
    internal bool TryWorldToFineCell(Vector2 posXZ, out int unifiedCellIndex)
    {
        if (!FineGridActive)
        {
            unifiedCellIndex = -1;
            return false;
        }

        var c = (int)MathF.Floor((posXZ.X - FineOriginXZ.X) / FineResolution);
        var r = (int)MathF.Floor((posXZ.Y - FineOriginXZ.Y) / FineResolution);
        if (c < 0 || c >= FineCols || r < 0 || r >= FineRows)
        {
            unifiedCellIndex = -1;
            return false;
        }

        unifiedCellIndex = CoarseGridCapacity + (r * FineCols) + c;
        return true;
    }

    /// <summary>向二叉最小堆压入节点（按 <c>FCost</c> 与确定性 <c>NodeIndex</c> 严格破对称）。</summary>
    internal void HeapPush(int nodeIndex, float fCost)
    {
        if (OpenHeapCount >= MaxSippNodes)
            return;

        var i = OpenHeapCount++;
        OpenHeap[i] = new OpenHeapEntry(nodeIndex, fCost);
        while (i > 0)
        {
            var parent = (i - 1) >> 1;
            if (!IsHeapEntryBetter(OpenHeap[i], OpenHeap[parent]))
                break;
            (OpenHeap[parent], OpenHeap[i]) = (OpenHeap[i], OpenHeap[parent]);
            i = parent;
        }
    }

    /// <summary>弹出堆顶代价最小的节点。</summary>
    internal OpenHeapEntry HeapPop()
    {
        var top = OpenHeap[0];
        var last = --OpenHeapCount;
        if (last > 0)
        {
            OpenHeap[0] = OpenHeap[last];
            var i = 0;
            while (true)
            {
                var left = (i << 1) + 1;
                if (left >= last)
                    break;
                var right = left + 1;
                var smallest = (right < last && IsHeapEntryBetter(OpenHeap[right], OpenHeap[left])) ? right : left;
                if (!IsHeapEntryBetter(OpenHeap[smallest], OpenHeap[i]))
                    break;
                (OpenHeap[i], OpenHeap[smallest]) = (OpenHeap[smallest], OpenHeap[i]);
                i = smallest;
            }
        }

        return top;
    }

    private static bool IsHeapEntryBetter(OpenHeapEntry a, OpenHeapEntry b)
    {
        var diff = a.FCost - b.FCost;
        if (MathF.Abs(diff) > 1e-6f)
            return diff < 0f;
        return a.NodeIndex < b.NodeIndex;
    }

    /// <summary>计算二维坐标的 0.001y 量化规范排序键（100% 比特级确定性破对称）。</summary>
    public static long ComputeCanonicalPositionKey(Vector2 posXZ)
    {
        var qx = (long)MathF.Round(posXZ.X * 1000f) + 1_000_000L;
        var qz = (long)MathF.Round(posXZ.Y * 1000f) + 1_000_000L;
        return (qx << 24) ^ qz;
    }
}
