using System.Numerics;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.Trust;

/// <summary>宏观导航执行状态。</summary>
public enum MacroNavigationStatus : byte
{
    /// <summary>空闲，无活跃目标。</summary>
    Idle = 0,

    /// <summary>正在规划路径。</summary>
    Planning = 1,

    /// <summary>正在沿 Navex 路径移动。</summary>
    Moving = 2,

    /// <summary>导航已暂停。</summary>
    Paused = 3,

    /// <summary>已到达目标点。</summary>
    Arrived = 4,

    /// <summary>路径规划或执行失败。</summary>
    Failed = 5,

    /// <summary>无 Navex 时降级为直线方向移动提示。</summary>
    DegradedStraightLine = 6,

    /// <summary>被用户手动移动打断取消。</summary>
    UserCanceled = 7,

    /// <summary>因卡死中止。</summary>
    StuckAborted = 8
}

/// <summary>宏观导航单帧状态快照。</summary>
public readonly record struct MacroNavigationStep(
    MacroNavigationStatus Status,
    bool IsDegraded,
    Vector3? Destination,
    ulong ActivePlanId,
    int WaypointCount,
    Vector3 FallbackDirection,
    bool SessionEpochChanged);

/// <summary>
/// 宏观导航控制器：封装 <see cref="IMemApiNavigation"/> 的路径规划、重算、暂停、停止、到达检测与
/// <c>SessionEpoch</c> 变化感知；当 Navex 未安装或网格未就绪时优雅降级为直线方向移动提示。
/// </summary>
public sealed class MacroNavexController
{
    private readonly IMemApiNavigation _navigation;
    private ulong _activePlanId;
    private Vector3? _destination;
    private NavigationMoveMode _moveMode = NavigationMoveMode.Ground;
    private float _arrivalToleranceYalms = 0.35f;
    private long _lastSessionEpoch;
    private bool _hasSessionEpoch;
    private bool _isPaused;
    private MacroNavigationStatus _status = MacroNavigationStatus.Idle;

    /// <summary>使用导航 MemApi 构造宏观导航控制器。</summary>
    public MacroNavexController(IMemApiNavigation navigation)
    {
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _lastSessionEpoch = _navigation.IsAvailable ? _navigation.SessionEpoch : 0L;
        _hasSessionEpoch = _navigation.IsAvailable;
    }

    /// <summary>当前绑定的 Navex 导航计划 ID；无活跃计划或处于降级模式时为 0。</summary>
    public ulong ActivePlanId => _activePlanId;

    /// <summary>当前宏观目标世界坐标；空闲时为 null。</summary>
    public Vector3? CurrentDestination => _destination;

    /// <summary>最近一次观测到的 Navex 会话纪元。</summary>
    public long LastKnownSessionEpoch => _lastSessionEpoch;

    /// <summary>当前宏观导航状态。</summary>
    public MacroNavigationStatus Status => _status;

    /// <summary>当前是否处于无 Navex 直线降级模式。</summary>
    public bool IsDegradedMode => _status == MacroNavigationStatus.DegradedStraightLine;

    /// <summary>当前是否处于暂停状态。</summary>
    public bool IsPaused => _isPaused;

    /// <summary>当前生效的到达判定容差（雅尔姆）。</summary>
    public float ArrivalToleranceYalms => _arrivalToleranceYalms;

    /// <summary>当前是否有未到达的目标。</summary>
    public bool HasActiveTarget => _destination.HasValue
        && _status is MacroNavigationStatus.Planning
            or MacroNavigationStatus.Moving
            or MacroNavigationStatus.Paused
            or MacroNavigationStatus.DegradedStraightLine;

    /// <summary>
    /// 启动或切换前往 <paramref name="destination"/> 的宏观寻路。
    /// 若 Navex 不可用或地面网格未就绪，自动降级为直线方向提示模式。
    /// </summary>
    public bool StartMoveTo(
        Vector3 destination,
        NavigationMoveMode mode = NavigationMoveMode.Ground,
        float toleranceYalms = 0.35f)
    {
        if (!IsFinite(destination))
            return false;

        var clampedTolerance = float.IsFinite(toleranceYalms) ? Math.Clamp(toleranceYalms, 0.25f, 4.0f) : 0.35f;
        ReleaseActivePlan(stopNavigation: true);

        _destination = destination;
        _moveMode = mode;
        _arrivalToleranceYalms = clampedTolerance;
        _isPaused = false;

        if (!_navigation.IsAvailable || !_navigation.IsGroundReady)
        {
            _status = MacroNavigationStatus.DegradedStraightLine;
            return true;
        }

        _lastSessionEpoch = _navigation.SessionEpoch;
        _hasSessionEpoch = true;

        var planId = _navigation.MoveTo(destination, mode, clampedTolerance);
        if (planId == 0)
        {
            _status = MacroNavigationStatus.DegradedStraightLine;
            return false;
        }

        _activePlanId = planId;
        var info = _navigation.PlanGetInfo(planId);
        _status = info is { State: NavigationPlanState.PlanFailed }
            ? MacroNavigationStatus.Failed
            : info is { State: NavigationPlanState.Arrived }
                ? MacroNavigationStatus.Arrived
                : info is { State: NavigationPlanState.Planning }
                    ? MacroNavigationStatus.Planning
                    : MacroNavigationStatus.Moving;
        return _status != MacroNavigationStatus.Failed;
    }

    /// <summary>基于当前目标重新规划路径（用于卡死重算、切图纪元变化或从微观控制交回后恢复）。</summary>
    public bool Replan(Vector3 currentPos)
    {
        if (_destination is not { } dest)
            return false;

        if (HorizontalDistance(currentPos, dest) <= _arrivalToleranceYalms)
        {
            ReleaseActivePlan(stopNavigation: true);
            _status = MacroNavigationStatus.Arrived;
            return true;
        }

        return StartMoveTo(dest, _moveMode, _arrivalToleranceYalms);
    }

    /// <summary>暂停当前宏观移动（保留目标点以便后续恢复）。</summary>
    public void Pause()
    {
        if (!HasActiveTarget || _isPaused)
            return;

        _isPaused = true;
        if (_activePlanId != 0 && _navigation.IsAvailable)
            _navigation.MoveSetPaused(true);

        if (_status is MacroNavigationStatus.Moving or MacroNavigationStatus.Planning)
            _status = MacroNavigationStatus.Paused;
    }

    /// <summary>恢复已暂停的宏观移动。</summary>
    public void Resume()
    {
        if (!_isPaused)
            return;

        _isPaused = false;
        if (!_destination.HasValue)
        {
            _status = MacroNavigationStatus.Idle;
            return;
        }

        if (_activePlanId != 0 && _navigation.IsAvailable && _navigation.IsGroundReady)
        {
            _navigation.MoveSetPaused(false);
            _status = MacroNavigationStatus.Moving;
            return;
        }

        _status = _navigation.IsAvailable && _navigation.IsGroundReady
            ? MacroNavigationStatus.Moving
            : MacroNavigationStatus.DegradedStraightLine;
    }

    /// <summary>停止宏观寻路并释放 Navex 计划与目标点。</summary>
    public void Stop()
    {
        ReleaseActivePlan(stopNavigation: true);
        _destination = null;
        _isPaused = false;
        _status = MacroNavigationStatus.Idle;
    }

    /// <summary>
    /// 单帧更新宏观导航状态：检查 <c>SessionEpoch</c> 变化、跟踪到达/失败终态，并在无 Navex 时输出直线方向提示。
    /// </summary>
    public MacroNavigationStep Update(Vector3 currentPos)
    {
        var epochChanged = CheckSessionEpochChanged();

        if (_destination is not { } dest)
        {
            _status = MacroNavigationStatus.Idle;
            return new MacroNavigationStep(_status, false, null, 0UL, 0, Vector3.Zero, epochChanged);
        }

        // 先按水平距离做到达短路，避免容差内重复重算。
        var horizDist = HorizontalDistance(currentPos, dest);
        if (horizDist <= _arrivalToleranceYalms)
        {
            ReleaseActivePlan(stopNavigation: true);
            _isPaused = false;
            _status = MacroNavigationStatus.Arrived;
            return new MacroNavigationStep(_status, false, dest, 0UL, 0, Vector3.Zero, epochChanged);
        }

        // Navex 不可用或地面网格未就绪：降级为直线方向提示。
        if (!_navigation.IsAvailable || !_navigation.IsGroundReady)
        {
            ReleaseActivePlan(stopNavigation: false);
            _status = MacroNavigationStatus.DegradedStraightLine;
            var fallbackDir = _isPaused ? Vector3.Zero : ComputeHorizontalUnitDirection(currentPos, dest);
            return new MacroNavigationStep(_status, true, dest, 0UL, 0, fallbackDir, epochChanged);
        }

        // SessionEpoch 变化（切图或网格重建）：失效旧计划并在未暂停时自动重算。
        if (epochChanged)
        {
            ReleaseActivePlan(stopNavigation: true);
            if (!_isPaused)
            {
                StartMoveTo(dest, _moveMode, _arrivalToleranceYalms);
            }
            else
            {
                _status = MacroNavigationStatus.Paused;
            }
        }
        else if (_status == MacroNavigationStatus.DegradedStraightLine && !_isPaused)
        {
            // Navex 恢复就绪时自动升级回 Navex 规划。
            StartMoveTo(dest, _moveMode, _arrivalToleranceYalms);
        }

        if (_activePlanId == 0)
        {
            var degradedDir = _isPaused ? Vector3.Zero : ComputeHorizontalUnitDirection(currentPos, dest);
            return new MacroNavigationStep(_status, _status == MacroNavigationStatus.DegradedStraightLine, dest, 0UL, 0, degradedDir, epochChanged);
        }

        var info = _navigation.PlanGetInfo(_activePlanId);
        if (info is null)
        {
            _activePlanId = 0;
            _status = MacroNavigationStatus.Failed;
            return new MacroNavigationStep(_status, false, dest, 0UL, 0, Vector3.Zero, epochChanged);
        }

        _status = MapPlanState(info.Value.State);
        if (_status is MacroNavigationStatus.Arrived
            or MacroNavigationStatus.Failed
            or MacroNavigationStatus.UserCanceled
            or MacroNavigationStatus.StuckAborted)
        {
            var finishedPlanId = _activePlanId;
            _navigation.PlanRelease(finishedPlanId);
            _activePlanId = 0;
            return new MacroNavigationStep(_status, false, dest, 0UL, 0, Vector3.Zero, epochChanged);
        }

        return new MacroNavigationStep(
            _status,
            false,
            dest,
            _activePlanId,
            info.Value.Waypoints.Count,
            Vector3.Zero,
            epochChanged);
    }

    /// <summary>将当前 Navex 活跃计划的剩余路点投影到 XZ 平面写入缓冲区（供局部可行走补丁零 IPC 预填）。</summary>
    public int CopyActiveWaypointsXZ(Span<Vector2> destination)
    {
        if (destination.IsEmpty || _activePlanId == 0 || !_navigation.IsAvailable)
            return 0;

        var info = _navigation.PlanGetInfo(_activePlanId);
        if (info is null || info.Value.Waypoints.Count == 0)
            return 0;

        var waypoints = info.Value.Waypoints;
        var start = Math.Clamp(info.Value.CurrentStep, 0, waypoints.Count - 1);
        var written = 0;
        for (var i = start; i < waypoints.Count && written < destination.Length; i++)
        {
            var wp = waypoints[i];
            destination[written++] = new Vector2(wp.X, wp.Z);
        }

        return written;
    }

    private bool CheckSessionEpochChanged()
    {
        if (!_navigation.IsAvailable)
            return false;

        var currentEpoch = _navigation.SessionEpoch;
        if (!_hasSessionEpoch)
        {
            _lastSessionEpoch = currentEpoch;
            _hasSessionEpoch = true;
            return false;
        }

        if (currentEpoch == _lastSessionEpoch)
            return false;

        _lastSessionEpoch = currentEpoch;
        return true;
    }

    private void ReleaseActivePlan(bool stopNavigation)
    {
        if (stopNavigation && _navigation.IsAvailable && (_activePlanId != 0 || _navigation.CurrentPlanId != 0))
            _navigation.MoveStop();

        if (_activePlanId != 0)
        {
            if (_navigation.IsAvailable)
                _navigation.PlanRelease(_activePlanId);
            _activePlanId = 0;
        }
    }

    private static MacroNavigationStatus MapPlanState(NavigationPlanState state) => state switch
    {
        NavigationPlanState.Planning or NavigationPlanState.Ready => MacroNavigationStatus.Planning,
        NavigationPlanState.Moving => MacroNavigationStatus.Moving,
        NavigationPlanState.Paused => MacroNavigationStatus.Paused,
        NavigationPlanState.Arrived => MacroNavigationStatus.Arrived,
        NavigationPlanState.UserCanceled => MacroNavigationStatus.UserCanceled,
        NavigationPlanState.StuckAborted => MacroNavigationStatus.StuckAborted,
        NavigationPlanState.PlanFailed or NavigationPlanState.Canceled or NavigationPlanState.Invalid => MacroNavigationStatus.Failed,
        _ => MacroNavigationStatus.Failed
    };

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return MathF.Sqrt((dx * dx) + (dz * dz));
    }

    private static Vector3 ComputeHorizontalUnitDirection(Vector3 from, Vector3 to)
    {
        var dx = to.X - from.X;
        var dz = to.Z - from.Z;
        var lenSq = (dx * dx) + (dz * dz);
        if (lenSq < 1e-6f)
            return Vector3.Zero;
        var invLen = 1f / MathF.Sqrt(lenSq);
        return new Vector3(dx * invLen, 0f, dz * invLen);
    }

    private static bool IsFinite(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
