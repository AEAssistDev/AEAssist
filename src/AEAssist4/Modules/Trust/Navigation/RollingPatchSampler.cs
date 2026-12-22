using System.Numerics;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.Trust;

/// <summary>单帧滚动局部可行走位图采样统计。</summary>
public readonly record struct RollingPatchSampleStats(
    bool EpochInvalidated,
    bool NavexActive,
    int PrefilledCells,
    int ProbesIssued,
    int ValidationQueriesIssued);

/// <summary>
/// 走廊滚动局部可行走位图采样驱动器：
/// 1) 优先利用 <c>Navex.Plan.GetInfo</c> 活跃路径折线按 ±2.0y 胶囊免费预填主干（0 额外空间 IPC）；
/// 2) 每帧严格限流最多发出 4~8 次 <c>QueryGroundContains</c> 探针补齐周围脏格；
/// 3) 对 L0 落点仅在未知/边界格发 1 次 <c>Contains + HasLineOfSight</c> 终检，失败立即标墙；
/// 4) 无 Navex 时自动切入历史足迹胶囊 + 队友/怪物保守凸包 + 受阻方向 3s 软障碍降级模式。
/// 热路径零堆分配。
/// </summary>
public sealed class RollingPatchSampler
{
    /// <summary>允许的每帧最少探针数。</summary>
    public const int MinProbesPerFrame = 1;

    /// <summary>允许的每帧最大探针上限（严格 ≤ 8 次 IPC）。</summary>
    public const int MaxAllowedProbesPerFrame = 8;

    /// <summary>默认每帧脏格探针数（落于 4~8 推荐区间）。</summary>
    public const int DefaultMaxProbesPerFrame = 6;

    private readonly IMemApiNavigation _navigation;
    private readonly RollingWalkablePatch _patch;
    private readonly Vector2[] _waypointScratch = new Vector2[64];
    private int _maxProbesPerFrame;
    private int _lastValidationQueries;
    private RollingPatchSampleStats _lastFrameStats;

    /// <summary>构造滚动局部地形采样驱动器。</summary>
    public RollingPatchSampler(
        IMemApiNavigation navigation,
        RollingWalkablePatch patch,
        int maxProbesPerFrame = DefaultMaxProbesPerFrame)
    {
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _patch = patch ?? throw new ArgumentNullException(nameof(patch));
        _maxProbesPerFrame = Math.Clamp(maxProbesPerFrame, MinProbesPerFrame, MaxAllowedProbesPerFrame);
    }

    /// <summary>底层滚动可行走位图。</summary>
    public RollingWalkablePatch Patch => _patch;

    /// <summary>每帧允许发出的最大脏格探针数（硬限幅 1..8）。</summary>
    public int MaxProbesPerFrame
    {
        get => _maxProbesPerFrame;
        set => _maxProbesPerFrame = Math.Clamp(value, MinProbesPerFrame, MaxAllowedProbesPerFrame);
    }

    /// <summary>最近一帧的采样统计。</summary>
    public RollingPatchSampleStats LastFrameStats => _lastFrameStats;

    /// <summary>最近一帧总计发出的空间 IPC 查询数（探针 + 校验）。</summary>
    public int LastFrameIpcCount => _lastFrameStats.ProbesIssued + _lastFrameStats.ValidationQueriesIssued;

    /// <summary>
    /// 每帧更新局部可行走位图。
    /// 若提供 <paramref name="activeNavexPlanId"/> 则先免费预填路径折线胶囊，再按限流上限补采周围脏格。
    /// </summary>
    public RollingPatchSampleStats UpdateFrame(
        Vector3 playerPos3D,
        float nowSec,
        ulong activeNavexPlanId = 0,
        ReadOnlySpan<Vector2> fallbackEntitiesXZ = default,
        Vector2? blockedDirectionHint = null)
    {
        var playerXZ = new Vector2(playerPos3D.X, playerPos3D.Z);
        var navexReady = _navigation.IsAvailable && _navigation.IsGroundReady;
        _patch.HasNavexSupport = navexReady;

        var epoch = navexReady ? (ulong)Math.Max(0L, _navigation.SessionEpoch) : 0UL;
        var epochInvalidated = _patch.UpdateAnchor(playerXZ, epoch);

        var prefilled = 0;
        var probesIssued = 0;

        if (navexReady)
        {
            // 1. 免费预填：直接消费活跃 Navex 路径折线（±2.0y 胶囊），0 额外空间 IPC。
            var planId = activeNavexPlanId != 0 ? activeNavexPlanId : _navigation.CurrentPlanId;
            if (planId != 0)
            {
                var info = _navigation.PlanGetInfo(planId);
                if (info is { Waypoints.Count: > 0 })
                {
                    var waypoints = info.Value.Waypoints;
                    var start = Math.Clamp(info.Value.CurrentStep, 0, waypoints.Count - 1);
                    var count = 0;
                    for (var i = start; i < waypoints.Count && count < _waypointScratch.Length; i++)
                    {
                        var wp = waypoints[i];
                        _waypointScratch[count++] = new Vector2(wp.X, wp.Z);
                    }

                    if (count > 0)
                    {
                        prefilled = _patch.PrefillFromNavexPolyline(
                            _waypointScratch.AsSpan(0, count),
                            RollingWalkablePatch.DefaultNavexCapsuleRadiusYalms);
                    }
                }
            }

            // 2. 分摊探针：每帧严格不超过 _maxProbesPerFrame（<= 8）次 QueryGroundContains。
            Span<Vector2> dirtyCells = stackalloc Vector2[MaxAllowedProbesPerFrame];
            var dirtyCount = _patch.CollectDirtyProbeCells(playerXZ, dirtyCells, _maxProbesPerFrame);
            for (var i = 0; i < dirtyCount; i++)
            {
                var cellCenter = dirtyCells[i];
                var probePoint = new Vector3(cellCenter.X, playerPos3D.Y, cellCenter.Y);
                var walkable = _navigation.QueryGroundContains(probePoint);
                _patch.ApplyProbeResult(cellCenter, walkable);
                probesIssued++;
            }
        }
        else
        {
            // 无 Navex 降级：足迹胶囊 + 队友/怪物保守凸包 + 受阻方向 3s 软障碍。
            _patch.RecordFootprint(playerXZ);
            if (!fallbackEntitiesXZ.IsEmpty)
                _patch.UpdateFallbackEntityHull(fallbackEntitiesXZ);
        }

        if (blockedDirectionHint is { } blockedDir && blockedDir.LengthSquared() > 1e-6f)
        {
            _patch.RecordBlockedDirection(
                playerXZ,
                blockedDir,
                nowSec,
                RollingWalkablePatch.DefaultSoftObstacleDurationSec);
        }

        _lastFrameStats = new RollingPatchSampleStats(
            epochInvalidated,
            navexReady,
            prefilled,
            probesIssued,
            _lastValidationQueries);
        _lastValidationQueries = 0;
        return _lastFrameStats;
    }

    /// <summary>
    /// 对 L0 落点执行按需校验：
    /// 仅当落点位于未知格或边界格（邻接未知/墙体格）时才发 1 组 <c>QueryGroundContains + QueryGroundHasLineOfSight</c>；
    /// 已确认内部可行走格直接 0 IPC 放行，已确认墙体直接 0 IPC 拒绝，校验失败则立即将格标为墙体。
    /// </summary>
    public bool ValidateL0LandingPoint(Vector3 playerPos3D, Vector2 candidateXZ, float nowSec = 0f)
    {
        var state = _patch.GetCellState(candidateXZ);
        if (state == WalkableCellState.Blocked)
            return false;

        if (state == WalkableCellState.Walkable && IsInteriorWalkableCell(candidateXZ))
            return true;

        if (!_navigation.IsAvailable || !_navigation.IsGroundReady)
            return _patch.ContainsWalkable(candidateXZ, nowSec);

        var candidate3D = new Vector3(candidateXZ.X, playerPos3D.Y, candidateXZ.Y);
        _lastValidationQueries++;
        if (!_navigation.QueryGroundContains(candidate3D))
        {
            _patch.MarkBlockedAt(candidateXZ);
            return false;
        }

        _lastValidationQueries++;
        if (!_navigation.QueryGroundHasLineOfSight(playerPos3D, candidate3D))
        {
            _patch.MarkBlockedAt(candidateXZ);
            return false;
        }

        _patch.MarkWalkableAt(candidateXZ);
        return true;
    }

    /// <summary>记录一次受阻移动方向，在降级模式下生成持续 3s 的方向软障碍。</summary>
    public void RecordBlockedDirection(Vector2 originXZ, Vector2 blockedDir, float nowSec) =>
        _patch.RecordBlockedDirection(originXZ, blockedDir, nowSec, RollingWalkablePatch.DefaultSoftObstacleDurationSec);

    private bool IsInteriorWalkableCell(Vector2 worldPos)
    {
        if (!_patch.TryWorldToCell(worldPos, out var gx, out var gz))
            return false;

        if (gx <= 0 || gx >= RollingWalkablePatch.GridSide - 1 || gz <= 0 || gz >= RollingWalkablePatch.GridSide - 1)
            return false;

        var cells = _patch.Cells;
        const int side = RollingWalkablePatch.GridSide;
        return cells[((gz - 1) * side) + gx] == WalkableCellState.Walkable
            && cells[((gz + 1) * side) + gx] == WalkableCellState.Walkable
            && cells[(gz * side) + (gx - 1)] == WalkableCellState.Walkable
            && cells[(gz * side) + (gx + 1)] == WalkableCellState.Walkable;
    }
}
