using System.Numerics;

namespace AEAssist4.Mechanics;

/// <summary>同心扩散/收缩环（ConcentricAoeComponent）组件（零堆分配，支持圆→月环1→月环2…序列）。</summary>
public sealed class ConcentricAoeComponent : EncounterComponent
{
    private readonly uint[] _actionIds;
    private readonly float[] _innerRadii;
    private readonly float[] _outerRadii;
    private readonly float _intervalSec;
    private readonly bool _reverseOrder;
    private int _currentIndex = -1;
    private Vector2 _centerXZ;
    private float _nextHitSec;

    /// <summary>构造同心扩散/收缩环组件。</summary>
    public ConcentricAoeComponent(
        EncounterModule module,
        uint[] actionIds,
        float[] innerRadii,
        float[] outerRadii,
        float intervalSec = 2f,
        bool reverseOrder = false)
        : base(module)
    {
        _actionIds = actionIds ?? [];
        _innerRadii = innerRadii ?? [];
        _outerRadii = outerRadii ?? [];
        _intervalSec = MathF.Max(0.2f, intervalSec);
        _reverseOrder = reverseOrder;
    }

    /// <summary>当前激活环序号（-1 表示未激活）。</summary>
    public int CurrentStepIndex => _currentIndex;

    /// <inheritdoc />
    public override void Reset() => _currentIndex = -1;

    /// <inheritdoc />
    public override void RegisterOwnedIds(IMechanicSink sink)
    {
        for (var i = 0; i < _actionIds.Length; i++)
        {
            if (_actionIds[i] != 0u)
                sink.RegisterOwnedActionId(_actionIds[i]);
        }
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (_actionIds.Length == 0 || cast.ActionId != _actionIds[0])
            return;
        _centerXZ = cast.HasLocation ? cast.LocationXZ : caster.PosXZ;
        _currentIndex = _reverseOrder ? _actionIds.Length - 1 : 0;
        _nextHitSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f;
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (_currentIndex < 0 || _currentIndex >= _actionIds.Length)
            return;
        if (cast.ActionId != _actionIds[_currentIndex])
            return;

        _currentIndex += _reverseOrder ? -1 : 1;
        if (_currentIndex < 0 || _currentIndex >= _actionIds.Length)
            _currentIndex = -1;
        else
            _nextHitSec = nowSec + _intervalSec;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, IMechanicSink sink)
    {
        if (_currentIndex < 0 || _currentIndex >= _outerRadii.Length)
            return;
        var inner = _currentIndex < _innerRadii.Length ? _innerRadii[_currentIndex] : 0f;
        var outer = _outerRadii[_currentIndex];
        var id = _currentIndex < _actionIds.Length ? _actionIds[_currentIndex] : 8400u;
        var spec = inner > 0.05f
            ? HazardSpec.Donut(_centerXZ, inner, outer, world.NowSec, _nextHitSec, id: id)
            : HazardSpec.Circle(_centerXZ, outer, world.NowSec, _nextHitSec, id: id);
        sink.SubmitHazard(in spec);
    }
}
