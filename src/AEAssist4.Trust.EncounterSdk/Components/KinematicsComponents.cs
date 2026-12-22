using System.Numerics;

namespace AEAssist4.Trust.EncounterSdk.Components;

/// <summary>
/// 击退/吸引（Knockback）组件：追踪径向或定向击退并在非防击退免疫时提交 <see cref="SdkKinematicsKind.Knockback"/>。
/// </summary>
public sealed class Knockback : EncounterComponent
{
    private bool _active;
    private Vector2 _originXZ;
    private float _directionRad;
    private float _startSec;
    private float _endSec;

    /// <summary>构造击退/吸引组件。</summary>
    public Knockback(
        EncounterModule module,
        uint actionId,
        float distanceYalms,
        bool isRadial = true,
        bool ignoreImmunity = false,
        bool isDrawIn = false)
        : base(module)
    {
        ActionId = actionId;
        DistanceYalms = MathF.Max(0.5f, distanceYalms);
        IsRadial = isRadial;
        IgnoreImmunity = ignoreImmunity;
        IsDrawIn = isDrawIn;
    }

    /// <summary>监听的击退动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>击退距离（雅尔姆）。</summary>
    public float DistanceYalms { get; }

    /// <summary>是否为径向推开（false 表示按施法朝向定向推送）。</summary>
    public bool IsRadial { get; }

    /// <summary>是否无视防击退免疫。</summary>
    public bool IgnoreImmunity { get; }

    /// <summary>是否为吸引（反向位移）。</summary>
    public bool IsDrawIn { get; }

    /// <summary>当前是否处于击退窗口。</summary>
    public bool IsActiveCast => _active;

    /// <inheritdoc />
    public override void Reset() => _active = false;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != ActionId)
            return;

        _active = true;
        _originXZ = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
        _directionRad = cast.RotationRad;
        _startSec = nowSec;
        _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f;
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == ActionId)
            _active = false;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_active && world.NowSec > _endSec + 0.1f)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        var remaining = MathF.Max(0f, _endSec - world.NowSec);
        if (!IgnoreImmunity && world.HasKnockbackImmunity(world.Player.EntityId, remaining))
            return;

        sink.SubmitKinematicsOverride(new SdkKinematicsSpec
        {
            Kind = SdkKinematicsKind.Knockback,
            OriginXZ = _originXZ,
            DirectionRad = _directionRad,
            DistanceYalms = IsDrawIn ? -DistanceYalms : DistanceYalms,
            StartSec = _startSec,
            EndSec = _endSec,
            IsRadial = IsRadial,
            ImmuneCanNegate = !IgnoreImmunity,
            TargetPartyMask = PartyBitMask.All8
        });
    }
}

/// <summary>
/// 强制移动（ForcedMarch）组件：追踪前后左右强制移动状态，输出行进方向角与距离。
/// </summary>
public sealed class ForcedMarch : EncounterComponent
{
    private bool _active;
    private float _directionOffsetRad;
    private float _startSec;
    private float _endSec;

    /// <summary>构造强制移动组件。</summary>
    public ForcedMarch(
        EncounterModule module,
        uint forwardStatusId,
        uint backwardStatusId = 0u,
        uint leftStatusId = 0u,
        uint rightStatusId = 0u,
        float marchDistanceYalms = 12f)
        : base(module)
    {
        ForwardStatusId = forwardStatusId;
        BackwardStatusId = backwardStatusId;
        LeftStatusId = leftStatusId;
        RightStatusId = rightStatusId;
        MarchDistanceYalms = MathF.Max(1f, marchDistanceYalms);
    }

    /// <summary>向前强制移动状态 ID。</summary>
    public uint ForwardStatusId { get; }

    /// <summary>向后强制移动状态 ID。</summary>
    public uint BackwardStatusId { get; }

    /// <summary>向左强制移动状态 ID。</summary>
    public uint LeftStatusId { get; }

    /// <summary>向右强制移动状态 ID。</summary>
    public uint RightStatusId { get; }

    /// <summary>强制移动距离（雅尔姆）。</summary>
    public float MarchDistanceYalms { get; }

    /// <inheritdoc />
    public override void Reset() => _active = false;

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (!actor.IsPlayer)
            return;

        if (status.StatusId == ForwardStatusId && ForwardStatusId != 0u)
            Activate(0f, nowSec, status.RemainingSec);
        else if (status.StatusId == BackwardStatusId && BackwardStatusId != 0u)
            Activate(MathF.PI, nowSec, status.RemainingSec);
        else if (status.StatusId == LeftStatusId && LeftStatusId != 0u)
            Activate(MathF.PI * 0.5f, nowSec, status.RemainingSec);
        else if (status.StatusId == RightStatusId && RightStatusId != 0u)
            Activate(-MathF.PI * 0.5f, nowSec, status.RemainingSec);
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (actor.IsPlayer && (status.StatusId == ForwardStatusId || status.StatusId == BackwardStatusId ||
            status.StatusId == LeftStatusId || status.StatusId == RightStatusId))
        {
            _active = false;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        var marchDir = SdkMath.NormalizeSignedAngle(world.Player.FacingRad + _directionOffsetRad);
        sink.SubmitKinematicsOverride(new SdkKinematicsSpec
        {
            Kind = SdkKinematicsKind.ForcedMarch,
            OriginXZ = world.Player.PosXZ,
            DirectionRad = marchDir,
            DistanceYalms = MarchDistanceYalms,
            StartSec = _startSec,
            EndSec = _endSec,
            TargetPartyMask = world.PlayerSlot >= 0 ? PartyBitMask.FromSlot(world.PlayerSlot) : PartyBitMask.All8
        });
    }

    private void Activate(float offsetRad, float nowSec, float remainingSec)
    {
        _active = true;
        _directionOffsetRad = offsetRad;
        _startSec = nowSec;
        _endSec = nowSec + MathF.Max(0.5f, remainingSec);
    }
}

/// <summary>
/// 凝视背对（Gaze）组件：在石化/恐惧凝视咏唱期间向求解器提交 <see cref="SdkKinematicsKind.Gaze"/> 避视原点与判定时刻。
/// </summary>
public sealed class Gaze : EncounterComponent
{
    private bool _active;
    private Vector2 _originXZ;
    private float _startSec;
    private float _endSec;

    /// <summary>构造凝视机制组件。</summary>
    public Gaze(EncounterModule module, uint actionId, bool invertLookAt = false)
        : base(module)
    {
        ActionId = actionId;
        InvertLookAt = invertLookAt;
    }

    /// <summary>凝视动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>是否反向（要求必须直视而非背对）。</summary>
    public bool InvertLookAt { get; }

    /// <inheritdoc />
    public override void Reset() => _active = false;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != ActionId)
            return;
        _active = true;
        _originXZ = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
        _startSec = nowSec;
        _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f;
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == ActionId)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        sink.SubmitKinematicsOverride(new SdkKinematicsSpec
        {
            Kind = SdkKinematicsKind.Gaze,
            OriginXZ = _originXZ,
            StartSec = _startSec,
            EndSec = _endSec,
            ExtraParam = InvertLookAt ? 1 : 0,
            TargetPartyMask = PartyBitMask.All8
        });
    }
}

/// <summary>
/// 静止/持续移动（StayMove）组件：统一处理热病（Pyretic）、冻结（Freezing）与加速度炸弹（Acceleration）。
/// </summary>
public sealed class StayMove : EncounterComponent
{
    private bool _active;
    private SdkKinematicsKind _activeKind;
    private float _startSec;
    private float _endSec;

    /// <summary>构造静止/移动机制组件。</summary>
    public StayMove(
        EncounterModule module,
        uint pyreticStatusId = 0u,
        uint freezingStatusId = 0u,
        uint accelerationStatusId = 0u)
        : base(module)
    {
        PyreticStatusId = pyreticStatusId;
        FreezingStatusId = freezingStatusId;
        AccelerationStatusId = accelerationStatusId;
    }

    /// <summary>热病状态 ID。</summary>
    public uint PyreticStatusId { get; }

    /// <summary>冻结/必须移动状态 ID。</summary>
    public uint FreezingStatusId { get; }

    /// <summary>加速度炸弹状态 ID。</summary>
    public uint AccelerationStatusId { get; }

    /// <inheritdoc />
    public override void Reset() => _active = false;

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (!actor.IsPlayer)
            return;

        if (PyreticStatusId != 0u && status.StatusId == PyreticStatusId)
            Activate(SdkKinematicsKind.Pyretic, nowSec, status.RemainingSec);
        else if (FreezingStatusId != 0u && status.StatusId == FreezingStatusId)
            Activate(SdkKinematicsKind.Freezing, nowSec, status.RemainingSec);
        else if (AccelerationStatusId != 0u && status.StatusId == AccelerationStatusId)
            Activate(SdkKinematicsKind.Acceleration, nowSec, status.RemainingSec);
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (actor.IsPlayer &&
            ((PyreticStatusId != 0u && status.StatusId == PyreticStatusId) ||
             (FreezingStatusId != 0u && status.StatusId == FreezingStatusId) ||
             (AccelerationStatusId != 0u && status.StatusId == AccelerationStatusId)))
        {
            _active = false;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        sink.SubmitKinematicsOverride(new SdkKinematicsSpec
        {
            Kind = _activeKind,
            OriginXZ = world.Player.PosXZ,
            StartSec = _startSec,
            EndSec = _endSec,
            TargetPartyMask = world.PlayerSlot >= 0 ? PartyBitMask.FromSlot(world.PlayerSlot) : PartyBitMask.All8
        });
    }

    private void Activate(SdkKinematicsKind kind, float nowSec, float remainingSec)
    {
        _active = true;
        _activeKind = kind;
        _startSec = nowSec;
        _endSec = nowSec + MathF.Max(0.5f, remainingSec);
    }
}

/// <summary>
/// 冰面滑行（ThinIce）组件：在玩家获得冰面滑行状态期间提交滑行距离约束。
/// </summary>
public sealed class ThinIce : EncounterComponent
{
    private bool _active;
    private float _startSec;
    private float _endSec;

    /// <summary>构造冰面滑行组件。</summary>
    public ThinIce(EncounterModule module, uint statusId, float slideDistanceYalms = 10f)
        : base(module)
    {
        StatusId = statusId;
        SlideDistanceYalms = MathF.Max(1f, slideDistanceYalms);
    }

    /// <summary>冰面滑行状态 ID。</summary>
    public uint StatusId { get; }

    /// <summary>单次滑行距离（雅尔姆）。</summary>
    public float SlideDistanceYalms { get; }

    /// <inheritdoc />
    public override void Reset() => _active = false;

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (actor.IsPlayer && status.StatusId == StatusId)
        {
            _active = true;
            _startSec = nowSec;
            _endSec = nowSec + MathF.Max(0.5f, status.RemainingSec);
        }
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (actor.IsPlayer && status.StatusId == StatusId)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        sink.SubmitKinematicsOverride(new SdkKinematicsSpec
        {
            Kind = SdkKinematicsKind.ThinIce,
            OriginXZ = world.Player.PosXZ,
            DistanceYalms = SlideDistanceYalms,
            StartSec = _startSec,
            EndSec = _endSec,
            TargetPartyMask = world.PlayerSlot >= 0 ? PartyBitMask.FromSlot(world.PlayerSlot) : PartyBitMask.All8
        });
    }
}

/// <summary>
/// 错乱指路（TemporaryMisdirection）组件：在旋转指路状态期间提交 <see cref="SdkKinematicsKind.Misdirection"/> 覆写。
/// </summary>
public sealed class TemporaryMisdirection : EncounterComponent
{
    private bool _active;
    private float _startSec;
    private float _endSec;

    /// <summary>构造错乱指路组件。</summary>
    public TemporaryMisdirection(EncounterModule module, uint statusId)
        : base(module)
    {
        StatusId = statusId;
    }

    /// <summary>错乱指路状态 ID。</summary>
    public uint StatusId { get; }

    /// <inheritdoc />
    public override void Reset() => _active = false;

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (actor.IsPlayer && status.StatusId == StatusId)
        {
            _active = true;
            _startSec = nowSec;
            _endSec = nowSec + MathF.Max(0.5f, status.RemainingSec);
        }
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (actor.IsPlayer && status.StatusId == StatusId)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        sink.SubmitKinematicsOverride(new SdkKinematicsSpec
        {
            Kind = SdkKinematicsKind.Misdirection,
            OriginXZ = world.Player.PosXZ,
            StartSec = _startSec,
            EndSec = _endSec,
            TargetPartyMask = world.PlayerSlot >= 0 ? PartyBitMask.FromSlot(world.PlayerSlot) : PartyBitMask.All8
        });
    }
}

/// <summary>
/// 定向格挡/反击（DirectionalParry）组件：监听 Boss 定向反击状态并提交被封锁扇区方向提示。
/// </summary>
public sealed class DirectionalParry : EncounterComponent
{
    private bool _active;
    private ulong _sourceEntityId;
    private float _blockedOffsetRad;
    private float _endSec;

    /// <summary>构造定向格挡组件。</summary>
    public DirectionalParry(EncounterModule module, uint statusId, float blockedHalfAngleRad = MathF.PI / 4f)
        : base(module)
    {
        StatusId = statusId;
        BlockedHalfAngleRad = Math.Clamp(blockedHalfAngleRad, 0.1f, MathF.PI);
    }

    /// <summary>Boss 定向格挡状态 ID。</summary>
    public uint StatusId { get; }

    /// <summary>封锁扇区半角（弧度）。</summary>
    public float BlockedHalfAngleRad { get; }

    /// <inheritdoc />
    public override void Reset() => _active = false;

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId != StatusId)
            return;

        _active = true;
        _sourceEntityId = actor.EntityId;
        // 常规 ExtraParam 位编码（1=前, 2=后, 4=左, 8=右）转为主封锁偏移角。
        _blockedOffsetRad = status.ExtraParam switch
        {
            2 => MathF.PI,
            4 => MathF.PI * 0.5f,
            8 => -MathF.PI * 0.5f,
            _ => 0f
        };
        _endSec = nowSec + MathF.Max(0.5f, status.RemainingSec);
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == StatusId && actor.EntityId == _sourceEntityId)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active || !world.TryFindActor(_sourceEntityId, out var boss))
            return;

        sink.SubmitCombatHint(new SdkCombatHintSpec
        {
            Kind = SdkCombatHintKind.DirectionalParry,
            SourceEntityId = _sourceEntityId,
            ActionOrStatusId = StatusId,
            TriggerAtSec = _endSec,
            DirectionRad = SdkMath.NormalizeSignedAngle(boss.FacingRad + _blockedOffsetRad),
            ArcHalfAngleRad = BlockedHalfAngleRad,
            Severity = 3,
            HintCode = "directional_parry"
        });
    }
}
