using System.Numerics;

namespace AEAssist4.Trust;

/// <summary>
/// L1 粗栅格单元状态（按版本号懒清零，帧间零分配）。
/// </summary>
public struct CoarseCell
{
    /// <summary>最近初始化该格的帧代数。</summary>
    public uint Generation;

    /// <summary>与本粗格相交的危险原语位图（最多 64 个原语，供 L2 O(1) 宽相剔除）。</summary>
    public ulong HazardMask;

    /// <summary>64-bit 时空安全位图（每 bit = 0.25s，覆盖未来 16s；1 = 安全，0 = 被单原语完全覆盖）。</summary>
    public ulong SafeTimeMask;

    /// <summary>该粗格是否与可行走域相交。</summary>
    public bool IsWalkable;

    /// <summary>是否存在原语部分覆盖/多原语联合覆盖（保留乐观可通，交由 L2 解析窄缝校验）。</summary>
    public bool IsAmbiguous;

    /// <summary>压缩后的连续安全区间个数。</summary>
    public byte IntervalCount;

    /// <summary>是否已完成当前代的安全区间压缩。</summary>
    public bool IntervalsBuilt;
}

/// <summary>
/// 单格连续安全时间区间（由 64-bit <see cref="CoarseCell.SafeTimeMask"/> 压缩生成）。
/// </summary>
public readonly record struct SafeInterval(float StartSec, float EndSec);

/// <summary>
/// SIPP（Safe Interval Path Planning）状态节点，代表状态 <c>(CellIndex, IntervalId)</c>。
/// </summary>
public struct SippNode
{
    /// <summary>节点所属搜索代数（支持 L2 窄缝重搜独立代数懒清零）。</summary>
    public uint SearchGeneration;

    /// <summary>粗格索引。</summary>
    public int CellIndex;

    /// <summary>该格内安全区间编号（<c>255</c> 表示起点身处险境的紧急脱困状态）。</summary>
    public byte IntervalId;

    /// <summary>最早合法进入该区间的时间（秒，相对求解起算时刻）。</summary>
    public float ArrivalTimeSec;

    /// <summary>实际离开前驱节点的时刻（用于识别原地等待点）。</summary>
    public float DepartFromParentSec;

    /// <summary>累计代价 g。</summary>
    public float GCost;

    /// <summary>启发估计总代价 f = g + h。</summary>
    public float FCost;

    /// <summary>父节点在 <see cref="SolverWorkspace.SippNodes"/> 中的索引（-1 为起点）。</summary>
    public int ParentNodeIndex;

    /// <summary>是否已闭合（出堆展开）。</summary>
    public bool Closed;
}

/// <summary>
/// 二叉最小堆条目（引用 <see cref="SolverWorkspace.SippNodes"/> 下标）。
/// </summary>
public readonly record struct OpenHeapEntry(int NodeIndex, float FCost);

/// <summary>
/// L2 窄缝验证失败后封禁的粗格边或粗格（用于最多 2 轮局部重搜）。
/// </summary>
public readonly record struct BlockedCellEdge(int FromCell, int ToCell);

/// <summary>
/// 混合求解器可复用工作区：一次性预分配全部数组，通过单调 <see cref="Generation"/> 懒清零实现每帧零 GC 堆分配。
/// 仅供单线程同步调用。
/// </summary>
public sealed class SolverWorkspace
{
    /// <summary>最大单帧活跃危险原语数（对齐 64-bit <c>HazardMask</c>）。</summary>
    public const int MaxHazards = 64;

    /// <summary>最大粗栅格单元数。</summary>
    public const int MaxCells = 2048;

    /// <summary>单格最大连续安全区间数。</summary>
    public const int MaxIntervalsPerCell = 8;

    /// <summary>最大 SIPP 节点数。</summary>
    public const int MaxSippNodes = 4096;

    /// <summary>最大开放堆容量。</summary>
    public const int MaxOpenHeap = 4096;

    /// <summary>最大走廊长度。</summary>
    public const int MaxCorridorLength = 256;

    /// <summary>最大精修航点数。</summary>
    public const int MaxWaypoints = 64;

    /// <summary>最大窄缝封边数。</summary>
    public const int MaxBlockedEdges = 32;

    internal readonly HazardPrimitive[] Hazards = new HazardPrimitive[MaxHazards];
    internal readonly CoarseCell[] Cells = new CoarseCell[MaxCells];
    internal readonly SafeInterval[] CellIntervals = new SafeInterval[MaxCells * MaxIntervalsPerCell];
    internal readonly SippNode[] SippNodes = new SippNode[MaxSippNodes];
    internal readonly int[] CellIntervalNodeIndex = new int[MaxCells * MaxIntervalsPerCell];
    internal readonly uint[] CellIntervalNodeGen = new uint[MaxCells * MaxIntervalsPerCell];
    internal readonly OpenHeapEntry[] OpenHeap = new OpenHeapEntry[MaxOpenHeap];
    internal readonly int[] CorridorCells = new int[MaxCorridorLength];
    internal readonly float[] CorridorArrivalTimes = new float[MaxCorridorLength];
    internal readonly float[] CorridorDepartTimes = new float[MaxCorridorLength];
    internal readonly Vector2[] Waypoints = new Vector2[MaxWaypoints];
    internal readonly BlockedCellEdge[] BlockedEdges = new BlockedCellEdge[MaxBlockedEdges];

    /// <summary>当前帧的粗栅格代数序号。</summary>
    public uint CellGeneration { get; private set; }

    /// <summary>当前 SIPP 搜索代数序号（同一帧窄缝重搜可独立推进，无需重光栅化粗格）。</summary>
    public uint SearchGeneration { get; private set; }

    /// <summary>当前帧已装载的活跃原语数。</summary>
    public int ActiveHazardCount { get; internal set; }

    /// <summary>当前粗栅格列数。</summary>
    public int GridCols { get; internal set; }

    /// <summary>当前粗栅格行数。</summary>
    public int GridRows { get; internal set; }

    /// <summary>当前粗栅格左下角原点。</summary>
    public Vector2 GridOrigin { get; internal set; }

    /// <summary>当前粗栅格步长（yalms）。</summary>
    public float GridResolution { get; internal set; }

    /// <summary>当前帧输出的有效航点数。</summary>
    public int WaypointCount { get; internal set; }

    /// <summary>当前帧 L1 走廊长度。</summary>
    public int CorridorLength { get; internal set; }

    /// <summary>当前帧窄缝封边计数。</summary>
    internal int BlockedEdgeCount { get; set; }

    /// <summary>当前开放堆大小。</summary>
    internal int OpenHeapCount { get; set; }

    /// <summary>当前已分配 SIPP 节点计数。</summary>
    internal int SippNodeCount { get; set; }

    /// <summary>只读访问当前帧求解出的精修航点序列。</summary>
    public ReadOnlySpan<Vector2> RefinedWaypoints => Waypoints.AsSpan(0, WaypointCount);

    /// <summary>只读访问当前帧有效危险原语。</summary>
    public ReadOnlySpan<HazardPrimitive> ActiveHazards => Hazards.AsSpan(0, ActiveHazardCount);

    /// <summary>推进帧代数，完成零分配懒重置。</summary>
    internal void BeginFrame()
    {
        if (CellGeneration == uint.MaxValue)
        {
            Array.Clear(Cells);
            CellGeneration = 0;
        }

        CellGeneration++;
        ActiveHazardCount = 0;
        WaypointCount = 0;
        CorridorLength = 0;
        BlockedEdgeCount = 0;
    }

    /// <summary>推进一次 SIPP 搜索代数，保留粗格光栅化结果以支持零开销局部重搜。</summary>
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

    /// <summary>向二叉最小堆压入节点。</summary>
    internal void HeapPush(int nodeIndex, float fCost)
    {
        if (OpenHeapCount >= MaxOpenHeap)
            return;

        var i = OpenHeapCount++;
        OpenHeap[i] = new OpenHeapEntry(nodeIndex, fCost);
        while (i > 0)
        {
            var parent = (i - 1) >> 1;
            if (OpenHeap[parent].FCost <= OpenHeap[i].FCost)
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
                var smallest = (right < last && OpenHeap[right].FCost < OpenHeap[left].FCost) ? right : left;
                if (OpenHeap[i].FCost <= OpenHeap[smallest].FCost)
                    break;
                (OpenHeap[i], OpenHeap[smallest]) = (OpenHeap[smallest], OpenHeap[i]);
                i = smallest;
            }
        }

        return top;
    }

    /// <summary>记录一条窄缝验证失败的封禁边（或当 <c>fromCell == toCell</c> 时封禁目标格）。</summary>
    internal void AddBlockedEdge(int fromCell, int toCell)
    {
        if (BlockedEdgeCount < MaxBlockedEdges)
            BlockedEdges[BlockedEdgeCount++] = new BlockedCellEdge(fromCell, toCell);
    }

    /// <summary>查询某条边或目标格是否在本次重搜中被封禁。</summary>
    internal bool IsEdgeBlocked(int fromCell, int toCell)
    {
        for (var i = 0; i < BlockedEdgeCount; i++)
        {
            var e = BlockedEdges[i];
            if ((e.FromCell == fromCell && e.ToCell == toCell)
                || (e.FromCell == toCell && e.ToCell == fromCell)
                || (e.FromCell == -1 && e.ToCell == toCell))
            {
                return true;
            }
        }

        return false;
    }
}
