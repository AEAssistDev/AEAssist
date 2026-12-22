using System.Numerics;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.Trust;

/// <summary>单一运动主权仲裁器的当前所有权状态。</summary>
public enum MovementOwner : byte
{
    /// <summary>无活跃自动移动，输入完全空闲。</summary>
    None = 0,

    /// <summary>由 Navex（或无 Navex 直线降级）持有宏观移动主权。</summary>
    MacroNavex = 1,

    /// <summary>
    /// RMIWalk Hook 互斥握手中间态：已向 Navex 发送 <c>MoveStop()</c>，
    /// 等待确认 <c>CurrentPlanId == 0</c> 后才允许 <see cref="IMemApiMovement"/> 驱动本地移动。
    /// </summary>
    HandoverPending = 2,

    /// <summary>由微观几何避险求解器持有移动主权。</summary>
    MicroSolver = 3,

    /// <summary>用户手动按键抢占（最高优先级，松键后保持 0.4s 迟滞锁）。</summary>
    UserManualOverride = 4
}

/// <summary>微观避险求解器向运动仲裁器提交的本帧移动请求（值类型，零分配）。</summary>
public readonly record struct MicroMovementRequest(
    bool IsActive,
    bool HasActiveHazard,
    Vector3 TargetPoint3D,
    Vector3 FallbackDirection3D = default)
{
    /// <summary>无微观避险需求。</summary>
    public static MicroMovementRequest None => default;

    /// <summary>由求解器输出与当前玩家高度构造微观移动请求。</summary>
    public static MicroMovementRequest FromSolverResult(in SolverResult result, float playerY, bool hasActiveHazard) =>
        new(
            IsActive: result.NeedsMove || hasActiveHazard,
            HasActiveHazard: hasActiveHazard,
            TargetPoint3D: new Vector3(result.NextWaypoint.X, playerY, result.NextWaypoint.Y),
            FallbackDirection3D: Vector3.Zero);
}

/// <summary>宏观导航向运动仲裁器提交的本帧移动请求（值类型，零分配）。</summary>
public readonly record struct MacroMovementRequest(
    bool IsActive,
    Vector3 Destination3D,
    bool IsDegradedStraightLine = false)
{
    /// <summary>无宏观移动需求。</summary>
    public static MacroMovementRequest None => default;
}

/// <summary>运动仲裁器单帧决策结果摘要。</summary>
public readonly record struct MovementArbiterDecision(
    MovementOwner Owner,
    bool LocalMovementActive,
    bool NavexStopRequested,
    bool WithinArrivalDeadband,
    float RemainingHysteresisSec);

/// <summary>
/// 单一运动主权仲裁器：
/// 严格执行优先级 <c>UserManualOverride</c>（松键后 0.4s 迟滞锁） &gt; <c>MicroSolver</c> &gt; <c>MacroNavex</c>；
/// 实现与 Navex <c>RMIWalk</c> 的 Hook 互斥握手（切微观前先调 <c>IMemApiNavigation.MoveStop()</c> 进入
/// <see cref="MovementOwner.HandoverPending"/> 直至确认 <c>CurrentPlanId == 0</c> 才驱动 <see cref="IMemApiMovement"/>）；
/// 脱险后保持 <c>MicroSolver</c> 至少 0.5s 且无活跃 AOE 才交回 <c>MacroNavex</c>，并对落点施加 0.25~0.4y 到达死区防抖。
/// </summary>
public sealed class MovementArbiter
{
    /// <summary>用户手动松键后的默认迟滞锁时长（0.4s）。</summary>
    public const float DefaultUserOverrideHysteresisSec = 0.4f;

    /// <summary>脱险后交回宏观导航前的最短微观保持时长（0.5s）。</summary>
    public const float DefaultMicroHoldAfterClearSec = 0.5f;

    /// <summary>允许的最小到达死区（0.25y）。</summary>
    public const float MinArrivalDeadbandYalms = 0.25f;

    /// <summary>允许的最大到达死区（0.40y）。</summary>
    public const float MaxArrivalDeadbandYalms = 0.40f;

    /// <summary>默认到达死区（0.30y）。</summary>
    public const float DefaultArrivalDeadbandYalms = 0.30f;

    private readonly IMemApiMovement _movement;
    private readonly IMemApiNavigation _navigation;
    private readonly MacroNavexController? _macroController;

    private MovementOwner _owner = MovementOwner.None;
    private float _userOverrideUntilSec = float.NegativeInfinity;
    private float _microHoldUntilSec = float.NegativeInfinity;
    private float _arrivalDeadbandYalms = DefaultArrivalDeadbandYalms;
    private float _userOverrideHysteresisSec = DefaultUserOverrideHysteresisSec;
    private float _microHoldAfterClearSec = DefaultMicroHoldAfterClearSec;
    private Vector3? _pendingMacroResumeDestination;

    /// <summary>构造单一运动主权仲裁器。</summary>
    public MovementArbiter(
        IMemApiMovement movement,
        IMemApiNavigation navigation,
        MacroNavexController? macroController = null)
    {
        _movement = movement ?? throw new ArgumentNullException(nameof(movement));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _macroController = macroController;
    }

    /// <summary>当前持有移动主权的模块。</summary>
    public MovementOwner Owner => _owner;

    /// <summary>落点到达死区半径（强制限幅 0.25~0.40y，防高频微调抽搐）。</summary>
    public float ArrivalDeadbandYalms
    {
        get => _arrivalDeadbandYalms;
        set => _arrivalDeadbandYalms = float.IsFinite(value)
            ? Math.Clamp(value, MinArrivalDeadbandYalms, MaxArrivalDeadbandYalms)
            : DefaultArrivalDeadbandYalms;
    }

    /// <summary>用户手动按键松开后的迟滞锁时长（秒，默认 0.4s）。</summary>
    public float UserOverrideHysteresisSec
    {
        get => _userOverrideHysteresisSec;
        set => _userOverrideHysteresisSec = float.IsFinite(value) ? Math.Clamp(value, 0f, 3.0f) : DefaultUserOverrideHysteresisSec;
    }

    /// <summary>脱险后交回宏观寻路前的最短微观保持时长（秒，默认 0.5s）。</summary>
    public float MicroHoldAfterClearSec
    {
        get => _microHoldAfterClearSec;
        set => _microHoldAfterClearSec = float.IsFinite(value) ? Math.Clamp(value, 0f, 3.0f) : DefaultMicroHoldAfterClearSec;
    }

    /// <summary>重置仲裁状态并立即停止本地移动与宏观寻路。</summary>
    public void Reset()
    {
        _movement.Stop();
        if (_navigation.IsAvailable && _navigation.CurrentPlanId != 0)
            _navigation.MoveStop();
        _owner = MovementOwner.None;
        _userOverrideUntilSec = float.NegativeInfinity;
        _microHoldUntilSec = float.NegativeInfinity;
        _pendingMacroResumeDestination = null;
    }

    /// <summary>
    /// 执行单帧运动主权仲裁与合法移动输出。
    /// </summary>
    public MovementArbiterDecision Update(
        Vector3 playerPos3D,
        in MicroMovementRequest micro,
        in MacroMovementRequest macro,
        float nowSec)
    {
        var navexStopRequested = false;

        // 1. 最高优先级：用户手动按键抢占 + 0.4s 松键迟滞锁。
        if (_movement.IsUserManualOverrideActive())
        {
            _userOverrideUntilSec = nowSec + _userOverrideHysteresisSec;
            navexStopRequested = ReleaseAllAutomatedMovement();
            _owner = MovementOwner.UserManualOverride;
            return new MovementArbiterDecision(
                _owner,
                LocalMovementActive: false,
                NavexStopRequested: navexStopRequested,
                WithinArrivalDeadband: false,
                RemainingHysteresisSec: _userOverrideHysteresisSec);
        }

        if (_owner == MovementOwner.UserManualOverride && nowSec < _userOverrideUntilSec)
        {
            _movement.Stop();
            return new MovementArbiterDecision(
                _owner,
                LocalMovementActive: false,
                NavexStopRequested: false,
                WithinArrivalDeadband: false,
                RemainingHysteresisSec: MathF.Max(0f, _userOverrideUntilSec - nowSec));
        }

        if (_owner == MovementOwner.UserManualOverride)
            _owner = MovementOwner.None;

        var wantsMicro = micro.IsActive || micro.HasActiveHazard;

        // 2. 处理 HandoverPending：等待 Navex 完全释放计划（CurrentPlanId == 0）后才驱动 IMemApiMovement。
        if (_owner == MovementOwner.HandoverPending)
        {
            if (_navigation.IsAvailable && _navigation.CurrentPlanId != 0)
            {
                // 严禁在 Navex 尚未清空计划时写本地移动，避免 RMIWalk 同帧双写竞争。
                _movement.Stop();
                return new MovementArbiterDecision(
                    MovementOwner.HandoverPending,
                    LocalMovementActive: false,
                    NavexStopRequested: false,
                    WithinArrivalDeadband: false,
                    RemainingHysteresisSec: 0f);
            }

            // 确认 CurrentPlanId == 0：正式接管至 MicroSolver 并初始化 0.5s 保持窗口。
            _owner = MovementOwner.MicroSolver;
            _microHoldUntilSec = nowSec + _microHoldAfterClearSec;
            return DriveMicroMovement(playerPos3D, in micro, nowSec);
        }

        // 3. 当微观避险请求激活时：优先级高于 MacroNavex。
        if (wantsMicro)
        {
            if (macro.IsActive)
                _pendingMacroResumeDestination = macro.Destination3D;

            // 若当前由 Navex 控制（或 Navex 存在活跃计划），先执行 Hook 互斥握手进入 HandoverPending。
            var navexHasPlan = _navigation.IsAvailable && _navigation.CurrentPlanId != 0;
            if (_owner == MovementOwner.MacroNavex || navexHasPlan)
            {
                _movement.Stop();
                if (navexHasPlan)
                {
                    _navigation.MoveStop();
                    navexStopRequested = true;
                }

                _owner = MovementOwner.HandoverPending;
                return new MovementArbiterDecision(
                    MovementOwner.HandoverPending,
                    LocalMovementActive: false,
                    NavexStopRequested: navexStopRequested,
                    WithinArrivalDeadband: false,
                    RemainingHysteresisSec: 0f);
            }

            if (_owner != MovementOwner.MicroSolver)
            {
                _owner = MovementOwner.MicroSolver;
                _microHoldUntilSec = nowSec + _microHoldAfterClearSec;
            }

            if (micro.HasActiveHazard)
                _microHoldUntilSec = MathF.Max(_microHoldUntilSec, nowSec + _microHoldAfterClearSec);

            return DriveMicroMovement(playerPos3D, in micro, nowSec);
        }

        // 4. 当前在 MicroSolver 且已脱险：必须保持 MicroSolver 至少 0.5s 且无活跃 AOE 才交回 MacroNavex。
        if (_owner == MovementOwner.MicroSolver)
        {
            var remainingHold = _microHoldUntilSec - nowSec;
            if (remainingHold > 1e-4f)
            {
                _movement.Stop();
                return new MovementArbiterDecision(
                    MovementOwner.MicroSolver,
                    LocalMovementActive: false,
                    NavexStopRequested: false,
                    WithinArrivalDeadband: true,
                    RemainingHysteresisSec: remainingHold);
            }

            // 保持窗结束：先彻底释放本地移动，再交回宏观控制。
            _movement.Stop();
            _owner = MovementOwner.None;
        }

        // 5. 宏观导航（MacroNavex 或无 Navex 直线降级）。
        if (macro.IsActive)
        {
            var dist = HorizontalDistance(playerPos3D, macro.Destination3D);
            if (dist <= _arrivalDeadbandYalms)
            {
                _movement.Stop();
                _owner = MovementOwner.MacroNavex;
                return new MovementArbiterDecision(
                    MovementOwner.MacroNavex,
                    LocalMovementActive: false,
                    NavexStopRequested: false,
                    WithinArrivalDeadband: true,
                    RemainingHysteresisSec: 0f);
            }

            _owner = MovementOwner.MacroNavex;

            if (macro.IsDegradedStraightLine || !_navigation.IsAvailable || !_navigation.IsGroundReady)
            {
                _movement.MoveTowards(macro.Destination3D, _arrivalDeadbandYalms);
                return new MovementArbiterDecision(
                    MovementOwner.MacroNavex,
                    LocalMovementActive: _movement.IsOverrideActive,
                    NavexStopRequested: false,
                    WithinArrivalDeadband: false,
                    RemainingHysteresisSec: 0f);
            }

            // Navex 可用时：严禁同时启用本地移动输入；若此前被微观打断且当前无活跃计划则自动恢复宏观寻路。
            _movement.Stop();
            if (_navigation.CurrentPlanId == 0 && _macroController is not null)
            {
                var resumeDest = _pendingMacroResumeDestination ?? macro.Destination3D;
                _pendingMacroResumeDestination = null;
                if (_macroController.CurrentDestination is null)
                    _macroController.StartMoveTo(resumeDest, toleranceYalms: _arrivalDeadbandYalms);
                else
                    _macroController.Replan(playerPos3D);
            }

            return new MovementArbiterDecision(
                MovementOwner.MacroNavex,
                LocalMovementActive: false,
                NavexStopRequested: false,
                WithinArrivalDeadband: false,
                RemainingHysteresisSec: 0f);
        }

        // 6. 无任何移动需求：释放全部移动控制。
        _movement.Stop();
        _owner = MovementOwner.None;
        return new MovementArbiterDecision(
            MovementOwner.None,
            LocalMovementActive: false,
            NavexStopRequested: false,
            WithinArrivalDeadband: true,
            RemainingHysteresisSec: 0f);
    }

    private MovementArbiterDecision DriveMicroMovement(Vector3 playerPos3D, in MicroMovementRequest micro, float nowSec)
    {
        if (micro.HasActiveHazard)
            _microHoldUntilSec = MathF.Max(_microHoldUntilSec, nowSec + _microHoldAfterClearSec);

        if (!micro.IsActive)
        {
            _movement.Stop();
            return new MovementArbiterDecision(
                MovementOwner.MicroSolver,
                LocalMovementActive: false,
                NavexStopRequested: false,
                WithinArrivalDeadband: true,
                RemainingHysteresisSec: MathF.Max(0f, _microHoldUntilSec - nowSec));
        }

        var dist = HorizontalDistance(playerPos3D, micro.TargetPoint3D);
        if (dist <= _arrivalDeadbandYalms)
        {
            // 到达死区内立即停步，杜绝小步高频抽搐。
            if (micro.FallbackDirection3D.LengthSquared() > 1e-6f)
            {
                _movement.MoveInDirection(micro.FallbackDirection3D);
                return new MovementArbiterDecision(
                    MovementOwner.MicroSolver,
                    LocalMovementActive: _movement.IsOverrideActive,
                    NavexStopRequested: false,
                    WithinArrivalDeadband: false,
                    RemainingHysteresisSec: MathF.Max(0f, _microHoldUntilSec - nowSec));
            }

            _movement.Stop();
            return new MovementArbiterDecision(
                MovementOwner.MicroSolver,
                LocalMovementActive: false,
                NavexStopRequested: false,
                WithinArrivalDeadband: true,
                RemainingHysteresisSec: MathF.Max(0f, _microHoldUntilSec - nowSec));
        }

        _movement.MoveTowards(micro.TargetPoint3D, _arrivalDeadbandYalms);
        return new MovementArbiterDecision(
            MovementOwner.MicroSolver,
            LocalMovementActive: _movement.IsOverrideActive,
            NavexStopRequested: false,
            WithinArrivalDeadband: false,
            RemainingHysteresisSec: MathF.Max(0f, _microHoldUntilSec - nowSec));
    }

    private bool ReleaseAllAutomatedMovement()
    {
        _movement.Stop();
        var stoppedNavex = false;
        if (_navigation.IsAvailable && _navigation.CurrentPlanId != 0)
        {
            _navigation.MoveStop();
            stoppedNavex = true;
        }

        return stoppedNavex;
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return MathF.Sqrt((dx * dx) + (dz * dz));
    }
}
