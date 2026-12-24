using System.Numerics;

namespace AEAssist4.Mechanics;

/// <summary>追踪连爆点名圈（ChasingAoeComponent）组件（零堆分配）。</summary>
public sealed class ChasingAoeComponent : EncounterComponent
{
    /// <summary>最大并发追踪目标数。</summary>
    public const int MaxChasers = 8;

    private struct Chaser
    {
        public ulong TargetId;
        public Vector2 LastPosXZ;
        public float NextHitSec;
        public int HitsRemaining;
    }

    private readonly Chaser[] _chasers = new Chaser[MaxChasers];
    private int _count;

    /// <summary>构造追踪连爆组件。</summary>
    public ChasingAoeComponent(
        EncounterModule module,
        uint firstActionId,
        uint repeatActionId,
        float radiusYalms,
        float intervalSec = 1.2f,
        int numHits = 4,
        uint iconId = 0u)
        : base(module)
    {
        FirstActionId = firstActionId;
        RepeatActionId = repeatActionId;
        IconId = iconId;
        RadiusYalms = MathF.Max(0.5f, radiusYalms);
        IntervalSec = MathF.Max(0.2f, intervalSec);
        NumHits = Math.Clamp(numHits, 1, 16);
    }

    /// <summary>首跳动作 ID。</summary>
    public uint FirstActionId { get; }
    /// <summary>后续追踪动作 ID。</summary>
    public uint RepeatActionId { get; }
    /// <summary>可选头顶标点 ID。</summary>
    public uint IconId { get; }
    /// <summary>单跳半径。</summary>
    public float RadiusYalms { get; }
    /// <summary>追踪间隔秒数。</summary>
    public float IntervalSec { get; }
    /// <summary>总追踪次数。</summary>
    public int NumHits { get; }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_chasers, 0, _count);
        _count = 0;
    }

    /// <inheritdoc />
    public override void RegisterOwnedIds(IMechanicSink sink)
    {
        if (FirstActionId != 0u)
            sink.RegisterOwnedActionId(FirstActionId);
        if (RepeatActionId != 0u)
            sink.RegisterOwnedActionId(RepeatActionId);
        if (IconId != 0u)
            sink.RegisterOwnedHeadmarkerId(IconId);
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (IconId == 0u || iconId != IconId || targetEntityId == 0UL || _count >= MaxChasers)
            return;
        _chasers[_count++] = new Chaser { TargetId = targetEntityId, NextHitSec = nowSec + IntervalSec, HitsRemaining = NumHits };
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != FirstActionId && (RepeatActionId == 0u || cast.ActionId != RepeatActionId))
            return;

        var pos = cast.HasLocation ? cast.LocationXZ : caster.PosXZ;
        for (var i = _count - 1; i >= 0; i--)
        {
            if (_chasers[i].TargetId != cast.TargetEntityId && Vector2.DistanceSquared(_chasers[i].LastPosXZ, pos) > 9f)
                continue;
            _chasers[i].LastPosXZ = pos;
            _chasers[i].HitsRemaining--;
            if (_chasers[i].HitsRemaining <= 0)
                RemoveAt(i);
            else
                _chasers[i].NextHitSec = nowSec + IntervalSec;
            return;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec > _chasers[i].NextHitSec + (IntervalSec * 2f))
            {
                RemoveAt(i);
                continue;
            }
            if (world.TryFindActor(_chasers[i].TargetId, out var target) && !target.IsDead)
                _chasers[i].LastPosXZ = target.PosXZ;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, IMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            ref readonly var c = ref _chasers[i];
            var id = FirstActionId ^ unchecked((uint)c.TargetId);
            sink.SubmitHazard(HazardSpec.Circle(
                c.LastPosXZ, RadiusYalms, world.NowSec, c.NextHitSec,
                HazardCertainty.AllyOwnedDynamic, c.TargetId, id, dangerWeight: 2f, isTrailingWave: true));
        }
    }

    private void RemoveAt(int index)
    {
        var remaining = _count - index - 1;
        if (remaining > 0) Array.Copy(_chasers, index + 1, _chasers, index, remaining);
        _chasers[--_count] = default;
    }
}
