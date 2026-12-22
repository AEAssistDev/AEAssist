using System.Numerics;

namespace AEAssist4.Trust;

/// <summary>
/// 滚动局部可行走位图的单格状态。
/// </summary>
public enum WalkableCellState : byte
{
    /// <summary>尚未采样（未知地形）。</summary>
    Unknown = 0,

    /// <summary>已确认可行走地面。</summary>
    Walkable = 1,

    /// <summary>已确认墙壁/掉崖/不可行走障碍。</summary>
    Blocked = 2
}

/// <summary>
/// 走廊滚动局部可行走位图（24y × 24y，1.5y 格 = 16 × 16 = 256 格）。
/// 按量化锚点原地滑动、按 Navex <c>SessionEpoch</c> 失效；支持 Navex 路径折线 ±2.0y 胶囊零 IPC 预填、
/// 限流脏格探针收集，以及无 Navex 时的降级模式（历史足迹胶囊 + 队友/怪物保守凸包 + 受阻方向 3s 软障碍）。
/// 全路径单线程零堆分配。
/// </summary>
public sealed class RollingWalkablePatch : IWalkableDomain
{
    /// <summary>每边格数（16 格 × 1.5y = 24y）。</summary>
    public const int GridSide = 16;

    /// <summary>总格数（256 格）。</summary>
    public const int CellCount = GridSide * GridSide;

    /// <summary>单格分辨率（1.5y）。</summary>
    public const float CellSizeYalms = 1.5f;

    /// <summary>总边长（24y）。</summary>
    public const float PatchExtentYalms = GridSide * CellSizeYalms;

    /// <summary>Navex 路径折线免费预填胶囊半径（2.0y）。</summary>
    public const float DefaultNavexCapsuleRadiusYalms = 2.0f;

    /// <summary>无 Navex 降级模式受阻方向软障碍默认持续秒数（3.0s）。</summary>
    public const float DefaultSoftObstacleDurationSec = 3.0f;

    private const int FootprintCapacity = 32;
    private const int SoftObstacleCapacity = 8;
    private const int HullBufferCapacity = 64;

    private readonly WalkableCellState[] _cells = new WalkableCellState[CellCount];
    private readonly Vector2[] _footprints = new Vector2[FootprintCapacity];
    private readonly SoftBlockedDirection[] _softObstacles = new SoftBlockedDirection[SoftObstacleCapacity];
    private readonly Vector2[] _hullWork = new Vector2[HullBufferCapacity];
    private readonly Vector2[] _hullVertices = new Vector2[HullBufferCapacity];

    private int _anchorCellX;
    private int _anchorCellZ;
    private bool _hasAnchor;
    private ulong _sessionEpoch;
    private int _footprintCount;
    private int _footprintHead;
    private int _hullCount;
    private float _hullExpandRadius = 1.5f;
    private int _softObstacleHead;

    /// <summary>是否处于 Navex 接入模式（false 时自动启用足迹+凸包+软障碍降级模式）。</summary>
    public bool HasNavexSupport { get; set; } = true;

    /// <summary>当前生效的 Navex 会话纪元。</summary>
    public ulong SessionEpoch => _sessionEpoch;

    /// <summary>当前位图左下角世界坐标（对应索引 (0, 0) 格的最小角）。</summary>
    public Vector2 OriginMin => new(_anchorCellX * CellSizeYalms, _anchorCellZ * CellSizeYalms);

    /// <summary>当前位图中心世界坐标。</summary>
    public Vector2 PatchCenter => OriginMin + new Vector2(PatchExtentYalms * 0.5f, PatchExtentYalms * 0.5f);

    /// <summary>当前是否已初始化锚点。</summary>
    public bool HasAnchor => _hasAnchor;

    /// <summary>只读访问 256 格状态（行主序 <c>gy * 16 + gx</c>，供 2D 雷达直接渲染走廊墙体）。</summary>
    public ReadOnlySpan<WalkableCellState> Cells => _cells;

    /// <summary>降级模式下当前保守凸包顶点数。</summary>
    public int FallbackHullVertexCount => _hullCount;

    /// <summary>降级模式下当前保守凸包顶点只读视图。</summary>
    public ReadOnlySpan<Vector2> FallbackHullVertices => _hullVertices.AsSpan(0, _hullCount);

    /// <summary>清空全部位图、足迹、凸包与软障碍状态。</summary>
    public void Reset()
    {
        Array.Fill(_cells, WalkableCellState.Unknown);
        _hasAnchor = false;
        _footprintCount = 0;
        _footprintHead = 0;
        _hullCount = 0;
        Array.Clear(_softObstacles);
        _softObstacleHead = 0;
    }

    /// <summary>
    /// 以玩家坐标和 <paramref name="sessionEpoch"/> 更新滚动锚点。
    /// 若纪元变化则整块失效清零；若锚点跨格则原地平移保留已采样格，零堆分配。
    /// </summary>
    public bool UpdateAnchor(Vector2 playerPos, ulong sessionEpoch)
    {
        var epochInvalidated = _hasAnchor && sessionEpoch != _sessionEpoch;
        if (epochInvalidated)
        {
            Reset();
        }

        _sessionEpoch = sessionEpoch;

        // 使玩家位于 16×16 补丁中心附近：原点落在量化格坐标。
        var desiredOriginX = (int)MathF.Floor(playerPos.X / CellSizeYalms) - (GridSide / 2);
        var desiredOriginZ = (int)MathF.Floor(playerPos.Y / CellSizeYalms) - (GridSide / 2);

        if (!_hasAnchor)
        {
            _anchorCellX = desiredOriginX;
            _anchorCellZ = desiredOriginZ;
            _hasAnchor = true;
            return epochInvalidated;
        }

        var shiftX = desiredOriginX - _anchorCellX;
        var shiftZ = desiredOriginZ - _anchorCellZ;
        if (shiftX == 0 && shiftZ == 0)
            return epochInvalidated;

        Span<WalkableCellState> scratch = stackalloc WalkableCellState[CellCount];
        scratch.Fill(WalkableCellState.Unknown);

        for (var gz = 0; gz < GridSide; gz++)
        {
            var srcZ = gz + shiftZ;
            if ((uint)srcZ >= GridSide)
                continue;

            for (var gx = 0; gx < GridSide; gx++)
            {
                var srcX = gx + shiftX;
                if ((uint)srcX >= GridSide)
                    continue;

                scratch[(gz * GridSide) + gx] = _cells[(srcZ * GridSide) + srcX];
            }
        }

        scratch.CopyTo(_cells);
        _anchorCellX = desiredOriginX;
        _anchorCellZ = desiredOriginZ;
        return epochInvalidated;
    }

    /// <summary>
    /// 免费预填：将 Navex 路径折线按 <paramref name="capsuleRadiusYalms"/>（默认 ±2.0y）胶囊直接标为可行走，0 额外 IPC。
    /// </summary>
    public int PrefillFromNavexPolyline(ReadOnlySpan<Vector2> waypoints, float capsuleRadiusYalms = DefaultNavexCapsuleRadiusYalms)
    {
        if (!_hasAnchor || waypoints.Length == 0)
            return 0;

        var marked = 0;
        if (waypoints.Length == 1)
            return StampCapsule(waypoints[0], waypoints[0], capsuleRadiusYalms);

        for (var i = 0; i < waypoints.Length - 1; i++)
            marked += StampCapsule(waypoints[i], waypoints[i + 1], capsuleRadiusYalms);

        return marked;
    }

    /// <summary>
    /// 分摊脏格探针收集：按距离 <paramref name="focusPos"/> 由近及远，最多返回 <paramref name="maxProbes"/>（通常 4~8）个
    /// 仍为 <see cref="WalkableCellState.Unknown"/> 的格心坐标供外部限流调用 Navex 查询。零堆分配。
    /// </summary>
    public int CollectDirtyProbeCells(Vector2 focusPos, Span<Vector2> outCellCenters, int maxProbes = 8)
    {
        if (!_hasAnchor || maxProbes <= 0 || outCellCenters.Length == 0)
            return 0;

        var limit = Math.Min(maxProbes, outCellCenters.Length);
        Span<float> bestDistSq = stackalloc float[limit];
        bestDistSq.Fill(float.PositiveInfinity);
        var count = 0;

        for (var gz = 0; gz < GridSide; gz++)
        {
            for (var gx = 0; gx < GridSide; gx++)
            {
                if (_cells[(gz * GridSide) + gx] != WalkableCellState.Unknown)
                    continue;

                var center = GetCellCenter(gx, gz);
                var dSq = Vector2.DistanceSquared(focusPos, center);

                if (count < limit)
                {
                    var insertAt = count;
                    while (insertAt > 0 && dSq < bestDistSq[insertAt - 1])
                    {
                        bestDistSq[insertAt] = bestDistSq[insertAt - 1];
                        outCellCenters[insertAt] = outCellCenters[insertAt - 1];
                        insertAt--;
                    }

                    bestDistSq[insertAt] = dSq;
                    outCellCenters[insertAt] = center;
                    count++;
                }
                else if (dSq < bestDistSq[limit - 1])
                {
                    var insertAt = limit - 1;
                    while (insertAt > 0 && dSq < bestDistSq[insertAt - 1])
                    {
                        bestDistSq[insertAt] = bestDistSq[insertAt - 1];
                        outCellCenters[insertAt] = outCellCenters[insertAt - 1];
                        insertAt--;
                    }

                    bestDistSq[insertAt] = dSq;
                    outCellCenters[insertAt] = center;
                }
            }
        }

        return count;
    }

    /// <summary>写回单次 Navex 探针或 L0 落点校验结果。</summary>
    public bool ApplyProbeResult(Vector2 worldPos, bool isWalkable) =>
        SetCellState(worldPos, isWalkable ? WalkableCellState.Walkable : WalkableCellState.Blocked);

    /// <summary>直接将指定世界坐标所在格标记为不可行走墙体。</summary>
    public bool MarkBlockedAt(Vector2 worldPos) => SetCellState(worldPos, WalkableCellState.Blocked);

    /// <summary>直接将指定世界坐标所在格标记为可行走。</summary>
    public bool MarkWalkableAt(Vector2 worldPos) => SetCellState(worldPos, WalkableCellState.Walkable);

    /// <summary>无 Navex 降级：记录玩家历史足迹，并将相邻足迹胶囊标为可行走。</summary>
    public void RecordFootprint(Vector2 playerPos, float footprintRadiusYalms = 1.5f)
    {
        if (_footprintCount > 0)
        {
            var prevIndex = (_footprintHead - 1 + FootprintCapacity) % FootprintCapacity;
            var prev = _footprints[prevIndex];
            var distSq = Vector2.DistanceSquared(prev, playerPos);
            if (distSq < 0.25f * 0.25f)
                return;

            // 仅连接合理连续移动（排除跨地图传送跳变）。
            if (distSq <= 16f * 16f && _hasAnchor)
                StampCapsule(prev, playerPos, footprintRadiusYalms);
        }
        else if (_hasAnchor)
        {
            StampCapsule(playerPos, playerPos, footprintRadiusYalms);
        }

        _footprints[_footprintHead] = playerPos;
        _footprintHead = (_footprintHead + 1) % FootprintCapacity;
        if (_footprintCount < FootprintCapacity)
            _footprintCount++;
    }

    /// <summary>
    /// 无 Navex 降级：用当前队友与怪物位置构建保守凸包（外扩 <paramref name="expandRadiusYalms"/>，默认 1.5y），
    /// 零堆分配（Andrew 单调链算法）。
    /// </summary>
    public int UpdateFallbackEntityHull(ReadOnlySpan<Vector2> entityPositions, float expandRadiusYalms = 1.5f)
    {
        _hullExpandRadius = MathF.Max(0f, expandRadiusYalms);
        var n = Math.Min(entityPositions.Length, HullBufferCapacity);
        if (n == 0)
        {
            _hullCount = 0;
            return 0;
        }

        for (var i = 0; i < n; i++)
            _hullWork[i] = entityPositions[i];

        // 插入排序（n <= 64 极快且零分配）。
        for (var i = 1; i < n; i++)
        {
            var key = _hullWork[i];
            var j = i - 1;
            while (j >= 0 && CompareLex(_hullWork[j], key) > 0)
            {
                _hullWork[j + 1] = _hullWork[j];
                j--;
            }

            _hullWork[j + 1] = key;
        }

        // 去重近重合点。
        var unique = 0;
        for (var i = 0; i < n; i++)
        {
            if (unique == 0 || Vector2.DistanceSquared(_hullWork[unique - 1], _hullWork[i]) > 1e-6f)
                _hullWork[unique++] = _hullWork[i];
        }

        if (unique <= 2)
        {
            for (var i = 0; i < unique; i++)
                _hullVertices[i] = _hullWork[i];
            _hullCount = unique;
            return _hullCount;
        }

        // Andrew 单调链：下凸壳 + 上凸壳（逆时针）。
        var k = 0;
        for (var i = 0; i < unique; i++)
        {
            while (k >= 2 && Cross(_hullVertices[k - 2], _hullVertices[k - 1], _hullWork[i]) <= 0f)
                k--;
            _hullVertices[k++] = _hullWork[i];
        }

        var lowerCount = k + 1;
        for (var i = unique - 2; i >= 0; i--)
        {
            while (k >= lowerCount && Cross(_hullVertices[k - 2], _hullVertices[k - 1], _hullWork[i]) <= 0f)
                k--;
            _hullVertices[k++] = _hullWork[i];
        }

        _hullCount = Math.Max(0, k - 1);
        return _hullCount;
    }

    /// <summary>无 Navex 降级：记录一次位移受阻方向，生成持续 3s 的方向软障碍防顶墙死循环。</summary>
    public void RecordBlockedDirection(
        Vector2 originPos,
        Vector2 blockedDir,
        float nowSec,
        float durationSec = DefaultSoftObstacleDurationSec)
    {
        var len = blockedDir.Length();
        if (len < 1e-5f)
            return;

        _softObstacles[_softObstacleHead] = new SoftBlockedDirection(
            originPos,
            blockedDir / len,
            nowSec + MathF.Max(0.1f, durationSec));
        _softObstacleHead = (_softObstacleHead + 1) % SoftObstacleCapacity;
    }

    /// <summary>判断从 <paramref name="from"/> 移向 <paramref name="to"/> 是否撞向尚未过期的受阻方向软障碍。</summary>
    public bool IsBlockedBySoftObstacle(Vector2 from, Vector2 to, float nowSec)
    {
        var move = to - from;
        var moveLen = move.Length();
        if (moveLen < 0.05f)
            return false;

        var moveDir = move / moveLen;
        for (var i = 0; i < SoftObstacleCapacity; i++)
        {
            ref readonly var obs = ref _softObstacles[i];
            if (obs.ExpireSec <= nowSec)
                continue;

            // 在受阻记录点附近 3.5y 内且移动方向落入受阻半锥（±45°，cos 45° ≈ 0.707）。
            if (Vector2.DistanceSquared(from, obs.Origin) <= 3.5f * 3.5f
                && Vector2.Dot(moveDir, obs.DirUnit) >= 0.7071f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>查询指定世界坐标对应的位图格状态（越出 24y 窗口返回 <see cref="WalkableCellState.Unknown"/>）。</summary>
    public WalkableCellState GetCellState(Vector2 worldPos)
    {
        if (!TryWorldToCell(worldPos, out var gx, out var gz))
            return WalkableCellState.Unknown;
        return _cells[(gz * GridSide) + gx];
    }

    /// <summary>
    /// 统一可行走查询：显式 <see cref="WalkableCellState.Blocked"/> 一律不可走；
    /// 显式 <see cref="WalkableCellState.Walkable"/> 一律可走；
    /// 对 <see cref="WalkableCellState.Unknown"/> 格在 Navex 模式下默认乐观可走（交由终检探针确认），
    /// 在无 Navex 降级模式下仅当落入历史足迹胶囊或队友/怪物保守凸包内才视为可走。
    /// </summary>
    public bool ContainsWalkable(Vector2 point, float nowSec, float extraMargin = 0f)
    {
        var state = GetCellState(point);
        if (state == WalkableCellState.Blocked)
            return false;
        if (state == WalkableCellState.Walkable)
            return true;

        if (HasNavexSupport)
            return true;

        return IsInsideFallbackDomain(point, extraMargin);
    }

    /// <summary>将目标点收敛至当前滚动补丁内的最近可行走位置。</summary>
    public Vector2 ClampWalkable(Vector2 point, float nowSec, float extraMargin = 0f)
    {
        if (ContainsWalkable(point, nowSec, extraMargin))
            return point;

        if (!_hasAnchor)
            return point;

        var best = point;
        var bestDistSq = float.PositiveInfinity;
        for (var gz = 0; gz < GridSide; gz++)
        {
            for (var gx = 0; gx < GridSide; gx++)
            {
                if (_cells[(gz * GridSide) + gx] != WalkableCellState.Walkable)
                    continue;

                var center = GetCellCenter(gx, gz);
                var dSq = Vector2.DistanceSquared(point, center);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = center;
                }
            }
        }

        return float.IsFinite(bestDistSq) ? best : point;
    }

    /// <inheritdoc />
    public void GetSearchAabb(Vector2 fallbackCenter, float fallbackHalfExtent, out Vector2 min, out Vector2 max)
    {
        if (_hasAnchor)
        {
            min = OriginMin;
            max = OriginMin + new Vector2(PatchExtentYalms, PatchExtentYalms);
            return;
        }

        min = fallbackCenter - new Vector2(fallbackHalfExtent, fallbackHalfExtent);
        max = fallbackCenter + new Vector2(fallbackHalfExtent, fallbackHalfExtent);
    }

    /// <summary>将世界坐标转为补丁内格坐标。</summary>
    public bool TryWorldToCell(Vector2 worldPos, out int gx, out int gz)
    {
        if (!_hasAnchor)
        {
            gx = 0;
            gz = 0;
            return false;
        }

        gx = (int)MathF.Floor(worldPos.X / CellSizeYalms) - _anchorCellX;
        gz = (int)MathF.Floor(worldPos.Y / CellSizeYalms) - _anchorCellZ;
        return (uint)gx < GridSide && (uint)gz < GridSide;
    }

    /// <summary>计算补丁内指定格的中心世界坐标。</summary>
    public Vector2 GetCellCenter(int gx, int gz) =>
        new((_anchorCellX + gx + 0.5f) * CellSizeYalms, (_anchorCellZ + gz + 0.5f) * CellSizeYalms);

    private bool SetCellState(Vector2 worldPos, WalkableCellState state)
    {
        if (!TryWorldToCell(worldPos, out var gx, out var gz))
            return false;
        _cells[(gz * GridSide) + gx] = state;
        return true;
    }

    private int StampCapsule(Vector2 a, Vector2 b, float radius)
    {
        var minX = MathF.Min(a.X, b.X) - radius;
        var maxX = MathF.Max(a.X, b.X) + radius;
        var minZ = MathF.Min(a.Y, b.Y) - radius;
        var maxZ = MathF.Max(a.Y, b.Y) + radius;

        var gx0 = Math.Clamp((int)MathF.Floor(minX / CellSizeYalms) - _anchorCellX, 0, GridSide - 1);
        var gx1 = Math.Clamp((int)MathF.Floor(maxX / CellSizeYalms) - _anchorCellX, 0, GridSide - 1);
        var gz0 = Math.Clamp((int)MathF.Floor(minZ / CellSizeYalms) - _anchorCellZ, 0, GridSide - 1);
        var gz1 = Math.Clamp((int)MathF.Floor(maxZ / CellSizeYalms) - _anchorCellZ, 0, GridSide - 1);

        var ab = b - a;
        var abLenSq = ab.LengthSquared();
        var radiusSq = radius * radius;
        var marked = 0;

        for (var gz = gz0; gz <= gz1; gz++)
        {
            for (var gx = gx0; gx <= gx1; gx++)
            {
                var idx = (gz * GridSide) + gx;
                if (_cells[idx] == WalkableCellState.Blocked)
                    continue;

                var c = GetCellCenter(gx, gz);
                var t = abLenSq > 1e-6f ? Math.Clamp(Vector2.Dot(c - a, ab) / abLenSq, 0f, 1f) : 0f;
                var closest = a + (ab * t);
                if (Vector2.DistanceSquared(c, closest) <= radiusSq)
                {
                    if (_cells[idx] != WalkableCellState.Walkable)
                        marked++;
                    _cells[idx] = WalkableCellState.Walkable;
                }
            }
        }

        return marked;
    }

    private bool IsInsideFallbackDomain(Vector2 point, float extraMargin)
    {
        // 1. 历史足迹胶囊检查（1.5y 半径）。
        var footRadius = MathF.Max(0.25f, 1.5f - extraMargin);
        var footRadiusSq = footRadius * footRadius;
        if (_footprintCount == 1)
        {
            var idx = (_footprintHead - 1 + FootprintCapacity) % FootprintCapacity;
            if (Vector2.DistanceSquared(point, _footprints[idx]) <= footRadiusSq)
                return true;
        }
        else if (_footprintCount > 1)
        {
            var start = (_footprintHead - _footprintCount + FootprintCapacity) % FootprintCapacity;
            for (var i = 0; i < _footprintCount - 1; i++)
            {
                var a = _footprints[(start + i) % FootprintCapacity];
                var b = _footprints[(start + i + 1) % FootprintCapacity];
                var ab = b - a;
                var lenSq = ab.LengthSquared();
                if (lenSq > 16f * 16f)
                    continue;
                var t = lenSq > 1e-6f ? Math.Clamp(Vector2.Dot(point - a, ab) / lenSq, 0f, 1f) : 0f;
                if (Vector2.DistanceSquared(point, a + (ab * t)) <= footRadiusSq)
                    return true;
            }
        }

        // 2. 队友/怪物保守凸包（外扩 _hullExpandRadius）。
        var effExpand = MathF.Max(0f, _hullExpandRadius - extraMargin);
        if (_hullCount == 1)
            return Vector2.DistanceSquared(point, _hullVertices[0]) <= effExpand * effExpand;
        if (_hullCount == 2)
        {
            var ab = _hullVertices[1] - _hullVertices[0];
            var lenSq = ab.LengthSquared();
            var t = lenSq > 1e-6f ? Math.Clamp(Vector2.Dot(point - _hullVertices[0], ab) / lenSq, 0f, 1f) : 0f;
            return Vector2.DistanceSquared(point, _hullVertices[0] + (ab * t)) <= effExpand * effExpand;
        }

        if (_hullCount >= 3)
        {
            var inside = true;
            var minDistSq = float.PositiveInfinity;
            for (var i = 0; i < _hullCount; i++)
            {
                var a = _hullVertices[i];
                var b = _hullVertices[(i + 1) % _hullCount];
                if (Cross(a, b, point) < 0f)
                    inside = false;
                var ab = b - a;
                var lenSq = ab.LengthSquared();
                var t = lenSq > 1e-6f ? Math.Clamp(Vector2.Dot(point - a, ab) / lenSq, 0f, 1f) : 0f;
                var dSq = Vector2.DistanceSquared(point, a + (ab * t));
                if (dSq < minDistSq)
                    minDistSq = dSq;
            }

            if (inside || minDistSq <= effExpand * effExpand)
                return true;
        }

        return false;
    }

    private static int CompareLex(Vector2 a, Vector2 b)
    {
        var cx = a.X.CompareTo(b.X);
        return cx != 0 ? cx : a.Y.CompareTo(b.Y);
    }

    private static float Cross(Vector2 o, Vector2 a, Vector2 b) =>
        ((a.X - o.X) * (b.Y - o.Y)) - ((a.Y - o.Y) * (b.X - o.X));

    private readonly record struct SoftBlockedDirection(Vector2 Origin, Vector2 DirUnit, float ExpireSec);
}

/// <summary>
/// 组合可行走域值类型：将固定 Boss 场地边界（<see cref="ArenaBounds"/>）与走廊滚动缓存（<see cref="RollingWalkablePatch"/>）
/// 统一为无虚派发、零装箱的热路径查询接口。
/// </summary>
public readonly struct WalkableDomain : IWalkableDomain
{
    /// <summary>创建组合可行走域。</summary>
    public WalkableDomain(ArenaBounds arena, RollingWalkablePatch? corridorPatch = null)
    {
        Arena = arena;
        CorridorPatch = corridorPatch;
    }

    /// <summary>Boss 场地边界（无界时交由走廊补丁决定）。</summary>
    public ArenaBounds Arena { get; }

    /// <summary>可选走廊滚动可行走位图。</summary>
    public RollingWalkablePatch? CorridorPatch { get; }

    /// <summary>从固定场地快速构造。</summary>
    public static WalkableDomain FromArena(ArenaBounds arena) => new(arena, null);

    /// <summary>从走廊滚动补丁快速构造。</summary>
    public static WalkableDomain FromCorridor(RollingWalkablePatch patch) => new(ArenaBounds.CreateUnbounded(), patch);

    /// <inheritdoc />
    public bool ContainsWalkable(Vector2 point, float nowSec, float extraMargin = 0f)
    {
        if (!Arena.IsUnbounded && !Arena.ContainsPlayer(point, extraMargin))
            return false;
        if (CorridorPatch is not null && !CorridorPatch.ContainsWalkable(point, nowSec, extraMargin))
            return false;
        return true;
    }

    /// <summary>乐观判断以 <paramref name="cellCenter"/> 为中心、外接半径 <paramref name="cellRadius"/> 的粗格是否与可行走域相交。</summary>
    public bool CellIntersectsWalkable(Vector2 cellCenter, float cellRadius, float nowSec)
    {
        if (!Arena.IsUnbounded)
        {
            if (Arena.Kind == ArenaBoundsKind.Circle)
            {
                var maxR = MathF.Max(0f, Arena.Param1 - Arena.PlayerEdgeInsetYalms) + cellRadius;
                if (Vector2.DistanceSquared(cellCenter, Arena.Center) > maxR * maxR)
                    return false;
            }
            else if (Arena.SignedDistanceInside(cellCenter, applyPlayerInset: true) < -cellRadius)
            {
                return false;
            }
        }

        if (CorridorPatch is not null)
        {
            var state = CorridorPatch.GetCellState(cellCenter);
            if (state == WalkableCellState.Blocked)
                return false;
            if (state == WalkableCellState.Unknown && !CorridorPatch.HasNavexSupport)
                return CorridorPatch.ContainsWalkable(cellCenter, nowSec);
        }

        return true;
    }

    /// <summary>判断某次移动是否命中走廊受阻方向软障碍。</summary>
    public bool IsBlockedBySoftObstacle(Vector2 from, Vector2 to, float nowSec) =>
        CorridorPatch is not null && CorridorPatch.IsBlockedBySoftObstacle(from, to, nowSec);

    /// <inheritdoc />
    public Vector2 ClampWalkable(Vector2 point, float nowSec, float extraMargin = 0f)
    {
        var p = !Arena.IsUnbounded ? Arena.ClampInside(point, applyPlayerInset: true, extraMargin: extraMargin) : point;
        if (CorridorPatch is not null && !CorridorPatch.ContainsWalkable(p, nowSec, extraMargin))
            p = CorridorPatch.ClampWalkable(p, nowSec, extraMargin);
        return p;
    }

    /// <inheritdoc />
    public void GetSearchAabb(Vector2 fallbackCenter, float fallbackHalfExtent, out Vector2 min, out Vector2 max)
    {
        if (!Arena.IsUnbounded && Arena.TryComputeAabb(out min, out max))
            return;
        if (CorridorPatch is not null)
        {
            CorridorPatch.GetSearchAabb(fallbackCenter, fallbackHalfExtent, out min, out max);
            return;
        }

        min = fallbackCenter - new Vector2(fallbackHalfExtent, fallbackHalfExtent);
        max = fallbackCenter + new Vector2(fallbackHalfExtent, fallbackHalfExtent);
    }
}
