using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.Mechanics;

/// <summary>单帧动态地面采样诊断统计（纯值类型，零堆分配）。</summary>
public readonly record struct DynamicFloorFrameStats(
    int RaysIssued,
    int CellsUpdated,
    bool DiffEmitted,
    int DisappearedCells,
    int RestoredCells);

/// <summary>
/// 动态地面物理拓扑采样器（单线程、热路径零堆分配）：
/// 驱动 <see cref="IMemApiCollision"/> 按每帧射线与耗时预算填充 <see cref="DynamicFloorGrid"/>，
/// 支持有限场地全量/事件重采样、无界场地 BFS 洪水填充防跳崖、<c>MapEffect</c> 延迟二次校验与 <c>trust.terrain.diff</c> 日志输出。
/// </summary>
public sealed class DynamicFloorSampler
{
    /// <summary>每帧默认最大物理射线探测预算。</summary>
    public const int DefaultMaxRaysPerFrame = 180;

    /// <summary>每帧默认最大 CPU 耗时预算（微秒）。</summary>
    public const long MaxFrameBudgetUs = 350L;

    /// <summary>收到 <c>MapEffect</c> 后延迟二次校验波次的间隔（秒，兼容动画延迟开关碰撞体）。</summary>
    public const float DelayedMapEffectVerifySec = 0.25f;

    /// <summary>触发整张网格失效重置的玩家垂直高度变化阈值（雅尔姆）。</summary>
    public const float ElevationResetDeltaYalms = 2.0f;

    /// <summary>无界场地触发滚动重锚定的水平偏移阈值（雅尔姆）。</summary>
    public const float UnboundedReanchorDistYalms = 12.0f;

    private const float ArenaReanchorDeltaYalms = 1.0f;
    private const float BarrierElevationDiffYalms = 0.75f;
    private const int MapEffectRingCapacity = 16;
    private const int UnboundedResampleBorderCells = 2;

    private readonly IMemApiCollision? _collision;
    private readonly DynamicFloorGrid _grid;
    private readonly IComputeClock? _computeClock;

    private readonly ushort[] _probeQueue = new ushort[DynamicFloorGrid.CellCount];
    private readonly byte[] _probeQueued = new byte[DynamicFloorGrid.CellCount];
    private readonly DynamicFloorCellState[] _diffBeforeCells = new DynamicFloorCellState[DynamicFloorGrid.CellCount];
    private readonly TerrainMapEffectEntry[] _recentMapEffects = new TerrainMapEffectEntry[MapEffectRingCapacity];
    private readonly float[] _recentMapEffectTimes = new float[MapEffectRingCapacity];

    private int _probeQueueHead;
    private int _probeQueueCount;
    private int _recentMapEffectCount;
    private int _recentMapEffectWriteIdx;

    private bool _hasReferenceY;
    private float _referenceY;
    private bool _anchoredToBoundedArena;
    private Vector2 _lastBoundedCenterXZ;

    private bool _delayedVerifyPending;
    private float _delayedVerifyAtSec;
    private bool _waveInProgress;
    private bool _emitDiffOnWaveComplete;
    private bool _diffSnapshotArmed;
    private Vector2 _diffAnchorOriginMinXZ;
    private bool _hadUnboundedFrontierShift;

    private DynamicFloorFrameStats _lastFrameStats;

    /// <summary>构造动态地面物理拓扑采样器。</summary>
    public DynamicFloorSampler(IMemApiCollision? collision, DynamicFloorGrid grid, IComputeClock? computeClock = null)
    {
        _collision = collision;
        _grid = grid ?? throw new ArgumentNullException(nameof(grid));
        _computeClock = computeClock;
    }

    /// <summary>采样器维护的动态地面物理拓扑网格。</summary>
    public DynamicFloorGrid Grid => _grid;

    /// <summary>底层物理碰撞射线接口当前是否可用。</summary>
    public bool IsCollisionAvailable => _collision is { IsAvailable: true };

    /// <summary>最近一帧的采样统计读数。</summary>
    public DynamicFloorFrameStats LastFrameStats => _lastFrameStats;

    /// <summary>清空采样队列、缓存事件、差异基线与底层网格状态。</summary>
    public void Reset()
    {
        ClearProbeQueue();
        Array.Clear(_diffBeforeCells);
        Array.Clear(_recentMapEffects);
        Array.Clear(_recentMapEffectTimes);
        _recentMapEffectCount = 0;
        _recentMapEffectWriteIdx = 0;
        _hasReferenceY = false;
        _referenceY = 0f;
        _anchoredToBoundedArena = false;
        _lastBoundedCenterXZ = Vector2.Zero;
        _delayedVerifyPending = false;
        _delayedVerifyAtSec = 0f;
        _waveInProgress = false;
        _emitDiffOnWaveComplete = false;
        _diffSnapshotArmed = false;
        _diffAnchorOriginMinXZ = Vector2.Zero;
        _hadUnboundedFrontierShift = false;
        _lastFrameStats = default;
        _grid.Reset();
    }

    /// <summary>单帧推进锚点管理、事件触发、预算制物理射线探测、连通性重算与差分日志上报。</summary>
    public void UpdateFrame(
        in CombatFrame frame,
        in ArenaBounds arena,
        Vector3 playerPos3D,
        float nowSec,
        string? dutyKey,
        string? stageId,
        bool didResetRun,
        bool stageChanged)
    {
        _lastFrameStats = default;

        if (_collision is not { IsAvailable: true })
        {
            if (_grid.HasData || _grid.HasAnchor || _probeQueueCount > 0 || _delayedVerifyPending)
                Reset();
            return;
        }

        if (!float.IsFinite(playerPos3D.X) || !float.IsFinite(playerPos3D.Y) || !float.IsFinite(playerPos3D.Z))
            return;

        if (didResetRun)
            Reset();

        // 垂直高度突变超阈值时整张网格失效重置（防止多层/上下楼误复用旧平面）。
        if (_hasReferenceY && MathF.Abs(playerPos3D.Y - _referenceY) > ElevationResetDeltaYalms)
            Reset();

        if (!_hasReferenceY)
        {
            _hasReferenceY = true;
            _referenceY = playerPos3D.Y;
        }

        var playerXZ = new Vector2(playerPos3D.X, playerPos3D.Z);
        var startedNewWave = false;

        // 锚定策略：有限场地固定锚定场地中心；无界场地以玩家为中心滚动并保留重叠区。
        if (!arena.IsUnbounded)
        {
            var centerChanged = !_anchoredToBoundedArena
                || !_grid.HasAnchor
                || Vector2.Distance(arena.Center, _lastBoundedCenterXZ) > ArenaReanchorDeltaYalms;
            if (centerChanged)
            {
                _grid.SetAnchorCenteredAt(arena.Center, _referenceY, preserveOverlap: false);
                ClearProbeQueue();
                _diffSnapshotArmed = false;
                _emitDiffOnWaveComplete = false;
                _delayedVerifyPending = false;
                _recentMapEffectCount = 0;
                _recentMapEffectWriteIdx = 0;
                _anchoredToBoundedArena = true;
                _lastBoundedCenterXZ = arena.Center;
                EnqueueBoundedArenaScan(in arena, playerXZ);
                startedNewWave = _probeQueueCount > 0;
            }
        }
        else
        {
            if (_anchoredToBoundedArena || !_grid.HasAnchor)
            {
                _grid.SetAnchorCenteredAt(playerXZ, _referenceY, preserveOverlap: false);
                ClearProbeQueue();
                _diffSnapshotArmed = false;
                _emitDiffOnWaveComplete = false;
                _delayedVerifyPending = false;
                _recentMapEffectCount = 0;
                _recentMapEffectWriteIdx = 0;
                _anchoredToBoundedArena = false;
                _lastBoundedCenterXZ = Vector2.Zero;
                EnqueueUnboundedSeed(playerXZ);
                startedNewWave = _probeQueueCount > 0;
            }
            else if (Vector2.Distance(playerXZ, _grid.CenterXZ) > UnboundedReanchorDistYalms)
            {
                _grid.SetAnchorCenteredAt(playerXZ, _referenceY, preserveOverlap: true);
                ClearProbeQueue();
                // 锚点平移后旧基线索引已错位，放弃本次差分比对。
                _diffSnapshotArmed = false;
                _emitDiffOnWaveComplete = false;
                EnqueueUnboundedFrontierCells(playerXZ);
                _hadUnboundedFrontierShift = true;
                startedNewWave = _probeQueueCount > 0;
            }
        }

        // 检测本帧 MapEffect / LegacyMapEffect 地形变化事件。
        var hasMapEffect = CollectMapEffects(frame.Events.Events.Span, nowSec);
        if (hasMapEffect)
        {
            ArmDiffSnapshotIfNeeded();
            EnqueueResampleWave(in arena, playerXZ);
            _delayedVerifyPending = true;
            _delayedVerifyAtSec = nowSec + DelayedMapEffectVerifySec;
            _emitDiffOnWaveComplete = true;
            startedNewWave = _probeQueueCount > 0;
        }
        else if (stageChanged)
        {
            EnqueueResampleWave(in arena, playerXZ);
            startedNewWave = startedNewWave || _probeQueueCount > 0;
        }

        // 预约二次校验波次到期（兼容动画延迟开关碰撞体）。
        if (_delayedVerifyPending && nowSec >= _delayedVerifyAtSec)
        {
            _delayedVerifyPending = false;
            ArmDiffSnapshotIfNeeded();
            EnqueueResampleWave(in arena, playerXZ);
            _emitDiffOnWaveComplete = true;
            startedNewWave = startedNewWave || _probeQueueCount > 0;
        }

        if (startedNewWave)
            _waveInProgress = true;

        // 稳态零开销：无待探测格时直接返回 0 射线。
        if (_probeQueueCount == 0)
            return;

        var raysIssued = 0;
        var cellsUpdated = 0;
        var startUs = _computeClock?.ElapsedMicroseconds ?? 0L;
        var isUnbounded = arena.IsUnbounded;

        while (_probeQueueCount > 0 && raysIssued < DefaultMaxRaysPerFrame)
        {
            if (_computeClock is not null && raysIssued > 0 && (_computeClock.ElapsedMicroseconds - startUs) >= MaxFrameBudgetUs)
                break;

            var idx = DequeueCell();
            var gx = idx % DynamicFloorGrid.GridSide;
            var gz = idx / DynamicFloorGrid.GridSide;
            var cellCenter = _grid.GetCellCenter(gx, gz);
            var prevState = _grid.GetCellState(gx, gz);

            raysIssued++;
            var hasFloor = _collision.TryProbeFloor(cellCenter, _referenceY, out var hit);
            var nextState = hasFloor ? DynamicFloorCellState.Walkable : DynamicFloorCellState.Blocked;
            var nextY = hasFloor ? hit.Point.Y : 0f;

            if (prevState != nextState || (hasFloor && MathF.Abs(_grid.GetFloorY(gx, gz) - nextY) > 0.05f))
            {
                _grid.SetCellState(gx, gz, nextState, nextY);
                cellsUpdated++;
            }

            if (hasFloor)
            {
                if (isUnbounded)
                    EnqueueUnknownNeighbors4(gx, gz);

                ProbeBarrierNeighborsIfStepped(gx, gz, cellCenter, nextY, ref raysIssued, startUs);
            }
        }

        var waveFinished = _probeQueueCount == 0;
        if (cellsUpdated > 0 || (waveFinished && _waveInProgress))
            _grid.RecomputeConnectivity(playerXZ, isUnbounded);

        var diffEmitted = false;
        var disappearedCells = 0;
        var restoredCells = 0;

        if (waveFinished && _waveInProgress)
        {
            _waveInProgress = false;
            _hadUnboundedFrontierShift = false;
            _grid.HasCompletedInitialScan = true;

            if (_emitDiffOnWaveComplete)
            {
                _emitDiffOnWaveComplete = false;
                if (_diffSnapshotArmed && _grid.AnchorOriginMinXZ == _diffAnchorOriginMinXZ)
                {
                    diffEmitted = ComputeAndEmitDiff(
                        dutyKey,
                        stageId,
                        out disappearedCells,
                        out restoredCells);
                }

                // 若仍有预约二次校验，则将当前状态刷新为二次校验基线，避免重复上报相同差分。
                if (_delayedVerifyPending)
                {
                    SnapshotBeforeCells();
                }
                else
                {
                    _diffSnapshotArmed = false;
                    _recentMapEffectCount = 0;
                    _recentMapEffectWriteIdx = 0;
                }
            }
        }
        else if (_hadUnboundedFrontierShift && cellsUpdated > 0)
        {
            // 平移过程中保持及时更新连通性。
            _grid.HasCompletedInitialScan = true;
        }

        _lastFrameStats = new DynamicFloorFrameStats(
            RaysIssued: raysIssued,
            CellsUpdated: cellsUpdated,
            DiffEmitted: diffEmitted,
            DisappearedCells: disappearedCells,
            RestoredCells: restoredCells);
    }

    private void ProbeBarrierNeighborsIfStepped(int gx, int gz, Vector2 cellCenter, float cellY, ref int totalRaysSoFar, long startUs)
    {
        if (_collision is null)
            return;

        ProbeSingleBarrierNeighbor(gx, gz, gx + 1, gz, cellCenter, cellY, ref totalRaysSoFar, startUs);
        ProbeSingleBarrierNeighbor(gx, gz, gx - 1, gz, cellCenter, cellY, ref totalRaysSoFar, startUs);
        ProbeSingleBarrierNeighbor(gx, gz, gx, gz + 1, cellCenter, cellY, ref totalRaysSoFar, startUs);
        ProbeSingleBarrierNeighbor(gx, gz, gx, gz - 1, cellCenter, cellY, ref totalRaysSoFar, startUs);
    }

    private void ProbeSingleBarrierNeighbor(
        int gx,
        int gz,
        int nx,
        int nz,
        Vector2 cellCenter,
        float cellY,
        ref int totalRaysSoFar,
        long startUs)
    {
        if ((uint)nx >= DynamicFloorGrid.GridSide || (uint)nz >= DynamicFloorGrid.GridSide)
            return;

        if (_grid.GetCellState(nx, nz) != DynamicFloorCellState.Walkable)
            return;

        var neighborY = _grid.GetFloorY(nx, nz);
        if (MathF.Abs(cellY - neighborY) <= BarrierElevationDiffYalms)
            return;

        if (totalRaysSoFar >= DefaultMaxRaysPerFrame)
            return;
        if (_computeClock is not null && (_computeClock.ElapsedMicroseconds - startUs) >= MaxFrameBudgetUs)
            return;

        totalRaysSoFar++;
        var neighborCenter = _grid.GetCellCenter(nx, nz);
        var blocked = _collision!.TryProbeHorizontalBarrier(cellCenter, neighborCenter, MathF.Min(cellY, neighborY), out _);
        _grid.SetBarrierBetween(gx, gz, nx, nz, blocked);
    }

    private bool CollectMapEffects(ReadOnlySpan<CombatEvent> events, float nowSec)
    {
        var any = false;
        for (var i = 0; i < events.Length; i++)
        {
            ref readonly var ev = ref events[i];
            if (ev.Kind is not (CombatEventKind.MapEffect or CombatEventKind.LegacyMapEffect))
                continue;

            any = true;
            TerrainMapEffectEntry entry;
            if (ev.Kind == CombatEventKind.MapEffect)
            {
                var s1 = (ushort)(ev.ActionId & 0xFFFFu);
                var s2 = (ushort)((ev.ActionId >> 16) & 0xFFFFu);
                entry = new TerrainMapEffectEntry(ev.AuxiliaryValue, ev.ActionId, s1, s2);
            }
            else
            {
                var s1 = (ushort)(ev.ActionId & 0xFFFFu);
                var s2 = (ushort)((ev.ActionId >> 16) & 0xFFFFu);
                entry = new TerrainMapEffectEntry(ev.ActionId & 0xFFu, ev.AuxiliaryValue, s1, s2);
            }

            _recentMapEffects[_recentMapEffectWriteIdx] = entry;
            _recentMapEffectTimes[_recentMapEffectWriteIdx] = nowSec;
            _recentMapEffectWriteIdx = (_recentMapEffectWriteIdx + 1) % MapEffectRingCapacity;
            if (_recentMapEffectCount < MapEffectRingCapacity)
                _recentMapEffectCount++;
        }
        return any;
    }

    private void ArmDiffSnapshotIfNeeded()
    {
        if (_diffSnapshotArmed)
            return;

        SnapshotBeforeCells();
    }

    private void SnapshotBeforeCells()
    {
        _grid.RawCells.CopyTo(_diffBeforeCells);
        _diffAnchorOriginMinXZ = _grid.AnchorOriginMinXZ;
        _diffSnapshotArmed = true;
    }

    private bool ComputeAndEmitDiff(
        string? dutyKey,
        string? stageId,
        out int disappearedCells,
        out int restoredCells)
    {
        disappearedCells = 0;
        restoredCells = 0;
        var hasDisAabb = false;
        var disMinX = float.PositiveInfinity;
        var disMinZ = float.PositiveInfinity;
        var disMaxX = float.NegativeInfinity;
        var disMaxZ = float.NegativeInfinity;

        var hasResAabb = false;
        var resMinX = float.PositiveInfinity;
        var resMinZ = float.PositiveInfinity;
        var resMaxX = float.NegativeInfinity;
        var resMaxZ = float.NegativeInfinity;

        var origin = _grid.AnchorOriginMinXZ;
        var current = _grid.RawCells;
        for (var gz = 0; gz < DynamicFloorGrid.GridSide; gz++)
        {
            var row = gz * DynamicFloorGrid.GridSide;
            var cellMinZ = origin.Y + (gz * DynamicFloorGrid.CellSizeYalms);
            var cellMaxZ = cellMinZ + DynamicFloorGrid.CellSizeYalms;
            for (var gx = 0; gx < DynamicFloorGrid.GridSide; gx++)
            {
                var idx = row + gx;
                var before = _diffBeforeCells[idx];
                var after = current[idx];
                if (before == DynamicFloorCellState.Walkable && after == DynamicFloorCellState.Blocked)
                {
                    disappearedCells++;
                    hasDisAabb = true;
                    var cellMinX = origin.X + (gx * DynamicFloorGrid.CellSizeYalms);
                    var cellMaxX = cellMinX + DynamicFloorGrid.CellSizeYalms;
                    if (cellMinX < disMinX) disMinX = cellMinX;
                    if (cellMaxX > disMaxX) disMaxX = cellMaxX;
                    if (cellMinZ < disMinZ) disMinZ = cellMinZ;
                    if (cellMaxZ > disMaxZ) disMaxZ = cellMaxZ;
                }
                else if (before == DynamicFloorCellState.Blocked && after == DynamicFloorCellState.Walkable)
                {
                    restoredCells++;
                    hasResAabb = true;
                    var cellMinX = origin.X + (gx * DynamicFloorGrid.CellSizeYalms);
                    var cellMaxX = cellMinX + DynamicFloorGrid.CellSizeYalms;
                    if (cellMinX < resMinX) resMinX = cellMinX;
                    if (cellMaxX > resMaxX) resMaxX = cellMaxX;
                    if (cellMinZ < resMinZ) resMinZ = cellMinZ;
                    if (cellMaxZ > resMaxZ) resMaxZ = cellMaxZ;
                }
            }
        }

        if (disappearedCells == 0 && restoredCells == 0)
            return false;

        Span<TerrainMapEffectEntry> effects = stackalloc TerrainMapEffectEntry[MapEffectRingCapacity];
        var effectCount = _recentMapEffectCount;
        if (effectCount > 0)
        {
            var startIdx = (_recentMapEffectWriteIdx - effectCount + MapEffectRingCapacity) % MapEffectRingCapacity;
            for (var i = 0; i < effectCount; i++)
                effects[i] = _recentMapEffects[(startIdx + i) % MapEffectRingCapacity];
        }

        CombatLog.TrustTerrainDiff(
            dutyKey,
            stageId,
            effects[..effectCount],
            disappearedCells,
            hasDisAabb,
            hasDisAabb ? disMinX : 0f,
            hasDisAabb ? disMinZ : 0f,
            hasDisAabb ? disMaxX : 0f,
            hasDisAabb ? disMaxZ : 0f,
            restoredCells,
            hasResAabb,
            hasResAabb ? resMinX : 0f,
            hasResAabb ? resMinZ : 0f,
            hasResAabb ? resMaxX : 0f,
            hasResAabb ? resMaxZ : 0f,
            _grid.ReachableCellCount,
            _grid.DisconnectedWalkableCellCount,
            src: nameof(DynamicFloorSampler));
        return true;
    }

    private void EnqueueResampleWave(in ArenaBounds arena, Vector2 playerXZ)
    {
        if (!arena.IsUnbounded)
        {
            EnqueueBoundedArenaScan(in arena, playerXZ);
            return;
        }

        // 无界场地：重采样全部已知格及其外扩 2 格边界。
        var raw = _grid.RawCells;
        var enqueuedAny = false;
        for (var gz = 0; gz < DynamicFloorGrid.GridSide; gz++)
        {
            var row = gz * DynamicFloorGrid.GridSide;
            for (var gx = 0; gx < DynamicFloorGrid.GridSide; gx++)
            {
                if (raw[row + gx] == DynamicFloorCellState.Unknown)
                    continue;

                enqueuedAny = true;
                var x0 = Math.Max(0, gx - UnboundedResampleBorderCells);
                var x1 = Math.Min(DynamicFloorGrid.GridSide - 1, gx + UnboundedResampleBorderCells);
                var z0 = Math.Max(0, gz - UnboundedResampleBorderCells);
                var z1 = Math.Min(DynamicFloorGrid.GridSide - 1, gz + UnboundedResampleBorderCells);
                for (var nz = z0; nz <= z1; nz++)
                {
                    for (var nx = x0; nx <= x1; nx++)
                        EnqueueCell(nx, nz);
                }
            }
        }

        if (!enqueuedAny)
            EnqueueUnboundedSeed(playerXZ);
    }

    private void EnqueueBoundedArenaScan(in ArenaBounds arena, Vector2 playerXZ)
    {
        if (_grid.TryWorldToCell(playerXZ, out var pgx, out var pgz))
            EnqueueCell(pgx, pgz);

        if (!arena.TryComputeAabb(out var min, out var max))
        {
            for (var gz = 0; gz < DynamicFloorGrid.GridSide; gz++)
                for (var gx = 0; gx < DynamicFloorGrid.GridSide; gx++)
                    EnqueueCell(gx, gz);
            return;
        }

        var pad = DynamicFloorGrid.CellSizeYalms;
        var origin = _grid.AnchorOriginMinXZ;
        var x0 = Math.Clamp((int)MathF.Floor((min.X - pad - origin.X) / DynamicFloorGrid.CellSizeYalms), 0, DynamicFloorGrid.GridSide - 1);
        var x1 = Math.Clamp((int)MathF.Floor((max.X + pad - origin.X) / DynamicFloorGrid.CellSizeYalms), 0, DynamicFloorGrid.GridSide - 1);
        var z0 = Math.Clamp((int)MathF.Floor((min.Y - pad - origin.Y) / DynamicFloorGrid.CellSizeYalms), 0, DynamicFloorGrid.GridSide - 1);
        var z1 = Math.Clamp((int)MathF.Floor((max.Y + pad - origin.Y) / DynamicFloorGrid.CellSizeYalms), 0, DynamicFloorGrid.GridSide - 1);

        for (var gz = z0; gz <= z1; gz++)
        {
            for (var gx = x0; gx <= x1; gx++)
                EnqueueCell(gx, gz);
        }
    }

    private void EnqueueUnboundedSeed(Vector2 playerXZ)
    {
        if (!_grid.TryWorldToCell(playerXZ, out var gx, out var gz))
            return;

        EnqueueCell(gx, gz);
        EnqueueUnknownNeighbors4(gx, gz);
    }

    private void EnqueueUnboundedFrontierCells(Vector2 playerXZ)
    {
        if (_grid.TryWorldToCell(playerXZ, out var pgx, out var pgz))
        {
            EnqueueCell(pgx, pgz);
            EnqueueUnknownNeighbors4(pgx, pgz);
        }

        var raw = _grid.RawCells;
        for (var gz = 0; gz < DynamicFloorGrid.GridSide; gz++)
        {
            var row = gz * DynamicFloorGrid.GridSide;
            for (var gx = 0; gx < DynamicFloorGrid.GridSide; gx++)
            {
                if (raw[row + gx] == DynamicFloorCellState.Walkable)
                    EnqueueUnknownNeighbors4(gx, gz);
            }
        }
    }

    private void EnqueueUnknownNeighbors4(int gx, int gz)
    {
        if (gx + 1 < DynamicFloorGrid.GridSide && _grid.GetCellState(gx + 1, gz) == DynamicFloorCellState.Unknown)
            EnqueueCell(gx + 1, gz);
        if (gx - 1 >= 0 && _grid.GetCellState(gx - 1, gz) == DynamicFloorCellState.Unknown)
            EnqueueCell(gx - 1, gz);
        if (gz + 1 < DynamicFloorGrid.GridSide && _grid.GetCellState(gx, gz + 1) == DynamicFloorCellState.Unknown)
            EnqueueCell(gx, gz + 1);
        if (gz - 1 >= 0 && _grid.GetCellState(gx, gz - 1) == DynamicFloorCellState.Unknown)
            EnqueueCell(gx, gz - 1);
    }

    private void EnqueueCell(int gx, int gz)
    {
        if ((uint)gx >= DynamicFloorGrid.GridSide || (uint)gz >= DynamicFloorGrid.GridSide)
            return;

        var idx = (gz * DynamicFloorGrid.GridSide) + gx;
        if (_probeQueued[idx] != 0 || _probeQueueCount >= _probeQueue.Length)
            return;

        _probeQueued[idx] = 1;
        var tail = (_probeQueueHead + _probeQueueCount) % _probeQueue.Length;
        _probeQueue[tail] = (ushort)idx;
        _probeQueueCount++;
    }

    private ushort DequeueCell()
    {
        var idx = _probeQueue[_probeQueueHead];
        _probeQueueHead = (_probeQueueHead + 1) % _probeQueue.Length;
        _probeQueueCount--;
        _probeQueued[idx] = 0;
        return idx;
    }

    private void ClearProbeQueue()
    {
        _probeQueueHead = 0;
        _probeQueueCount = 0;
        Array.Clear(_probeQueued);
    }
}
