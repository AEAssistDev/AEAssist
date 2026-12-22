using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// 绝神兵跨阶段蛮神觉醒追踪器（<see cref="KeepOnPhaseChange"/> 为 true）：
/// 记录迦楼罗 / 伊弗利特 / 泰坦的觉醒位掩码（<see cref="UWUModule.AwokenMaskKey"/>）与顺序通道，零堆分配。
/// </summary>
internal sealed class UwuAwokenTracker : EncounterComponent
{
    private long _awokenMask;

    /// <summary>构造蛮神觉醒追踪组件。</summary>
    public UwuAwokenTracker(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override bool KeepOnPhaseChange => true;

    /// <inheritdoc />
    public override void Reset() => _awokenMask = 0L;

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId != (uint)UWUModule.Sid.Woken)
            return;

        var (bit, orderCode) = actor.DataId switch
        {
            (uint)UWUModule.Oid.Garuda => (1L, (byte)1),
            (uint)UWUModule.Oid.Ifrit => (2L, (byte)2),
            (uint)UWUModule.Oid.Titan => (4L, (byte)3),
            _ => (0L, (byte)0)
        };

        if (bit == 0L || (_awokenMask & bit) != 0L)
            return;

        _awokenMask |= bit;
        Blackboard.SetInt64(UWUModule.AwokenMaskKey, _awokenMask);
        Blackboard.PushSequenceByte(UWUModule.PrimalOrderLane, orderCode);
    }
}

/// <summary>
/// 绝神兵跨阶段全屏减伤提示组件。
/// </summary>
internal sealed class UwuRaidwideTracker : EncounterComponent
{
    private bool _active;
    private uint _activeActionId;
    private ulong _sourceId;
    private float _endSec;

    /// <summary>构造全屏伤害提示组件。</summary>
    public UwuRaidwideTracker(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override bool KeepOnPhaseChange => true;

    /// <inheritdoc />
    public override void Reset()
    {
        _active = false;
        _activeActionId = 0u;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)UWUModule.Aid.AerialBlast
            or (uint)UWUModule.Aid.Hellfire
            or (uint)UWUModule.Aid.EarthenFury
            or (uint)UWUModule.Aid.TankPurge
            or (uint)UWUModule.Aid.Ultima)
        {
            _active = true;
            _activeActionId = cast.ActionId;
            _sourceId = caster.EntityId;
            _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4.0f;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (_active && cast.ActionId == _activeActionId)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        sink.SubmitCombatHint(new SdkCombatHintSpec
        {
            Kind = SdkCombatHintKind.Raidwide,
            SourceEntityId = _sourceId,
            ActionOrStatusId = _activeActionId,
            TriggerAtSec = _endSec,
            Severity = _activeActionId == (uint)UWUModule.Aid.Ultima ? (byte)5 : (byte)4,
            HintCode = _activeActionId == (uint)UWUModule.Aid.Ultima ? "uwu_tank_lb3" : "uwu_raidwide"
        });
    }
}

/// <summary>
/// 飞翎雨（FeatherRain）3y 落点与穿尾连躲组件。
/// </summary>
internal sealed class UwuFeatherRainComponent : EncounterComponent
{
    private readonly Vector2[] _origins = new Vector2[16];
    private readonly float[] _endSec = new float[16];
    private int _count;

    /// <summary>构造飞翎雨组件。</summary>
    public UwuFeatherRainComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset() => _count = 0;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != (uint)UWUModule.Aid.FeatherRain || _count >= _origins.Length)
            return;

        _origins[_count] = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
        _endSec[_count] = cast.EndSec > nowSec ? cast.EndSec : nowSec + 1.0f;
        _count++;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec > _endSec[i] + 0.15f)
            {
                var rem = _count - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_origins, i + 1, _origins, i, rem);
                    Array.Copy(_endSec, i + 1, _endSec, i, rem);
                }
                _count--;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(_origins[i], 3.2f, world.NowSec, _endSec[i], id: 110850u + (uint)i, dangerWeight: 3.0f));
        }
    }
}

/// <summary>
/// 迦楼罗邪轮旋风（WickedWheel）及觉醒二段月环（WickedTornado）组件。
/// </summary>
internal sealed class UwuWickedWheelComponent : EncounterComponent
{
    private bool _wheelActive;
    private bool _tornadoPending;
    private Vector2 _originXZ;
    private float _wheelEndSec;
    private float _tornadoEndSec;

    /// <summary>构造邪轮旋风组件。</summary>
    public UwuWickedWheelComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _wheelActive = false;
        _tornadoPending = false;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)UWUModule.Aid.WickedWheel or (uint)UWUModule.Aid.WickedWheelSister)
        {
            _wheelActive = true;
            _originXZ = caster.PosXZ;
            _wheelEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 3.0f;
            var garudaAwoken = (Blackboard.GetInt64(UWUModule.AwokenMaskKey) & 1L) != 0L;
            _tornadoPending = garudaAwoken && cast.ActionId == (uint)UWUModule.Aid.WickedWheel;
            _tornadoEndSec = _wheelEndSec + 2.5f;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)UWUModule.Aid.WickedWheel or (uint)UWUModule.Aid.WickedWheelSister)
            _wheelActive = false;
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)UWUModule.Aid.WickedTornado)
            _tornadoPending = false;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_wheelActive && world.NowSec > _wheelEndSec + 0.15f)
            _wheelActive = false;
        if (_tornadoPending && world.NowSec > _tornadoEndSec + 0.25f)
            _tornadoPending = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_wheelActive)
            sink.SubmitHazard(SdkHazardSpec.Circle(_originXZ, 8.7f, world.NowSec, _wheelEndSec, id: 110860u, dangerWeight: 3.5f));
        else if (_tornadoPending)
            sink.SubmitHazard(SdkHazardSpec.Donut(_originXZ, 8.0f, 22.0f, world.NowSec, _tornadoEndSec, id: 110870u, dangerWeight: 3.5f));
    }
}

/// <summary>
/// 迦楼罗寒风之歌（MistralSong）、大龙卷风与超级气旋连线（Mesohigh）组件。
/// </summary>
internal sealed class UwuMistralMesohighComponent : EncounterComponent
{
    private ulong _mistralTargetId;
    private float _mistralEndSec;
    private ulong _mesohighSourceId;
    private ulong _mesohighTargetId;
    private float _mesohighEndSec;
    private Vector2 _whirlwindPos;
    private float _whirlwindEndSec;

    /// <summary>构造寒风之歌与超级气旋连线组件。</summary>
    public UwuMistralMesohighComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _mistralTargetId = 0UL;
        _mesohighSourceId = 0UL;
        _mesohighTargetId = 0UL;
        _whirlwindEndSec = 0f;
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (iconId == (uint)UWUModule.IconId.MistralSong)
        {
            _mistralTargetId = targetEntityId != 0UL ? targetEntityId : actor.EntityId;
            _mistralEndSec = nowSec + 5.0f;
        }
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId == (uint)UWUModule.TetherId.Mesohigh)
        {
            _mesohighSourceId = source.EntityId;
            _mesohighTargetId = tether.TargetEntityId;
            _mesohighEndSec = nowSec + 6.0f;
        }
    }

    /// <inheritdoc />
    public override void OnUntethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (source.EntityId == _mesohighSourceId)
        {
            _mesohighSourceId = 0UL;
            _mesohighTargetId = 0UL;
        }
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)UWUModule.Aid.GreatWhirlwind)
        {
            _whirlwindPos = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
            _whirlwindEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 3.0f;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)UWUModule.Aid.MistralSongBoss or (uint)UWUModule.Aid.MistralSongAdds)
            _mistralTargetId = 0UL;
        else if (cast.ActionId == (uint)UWUModule.Aid.Mesohigh)
        {
            _mesohighSourceId = 0UL;
            _mesohighTargetId = 0UL;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_whirlwindEndSec > world.NowSec)
            sink.SubmitHazard(SdkHazardSpec.Circle(_whirlwindPos, 8.0f, world.NowSec, _whirlwindEndSec, id: 110730u, dangerWeight: 3.0f));

        if (_mistralTargetId != 0UL && world.NowSec <= _mistralEndSec && world.TryFindActor(_mistralTargetId, out var target))
        {
            var srcPos = world.HasPrimaryBoss ? world.PrimaryBoss.PosXZ : UWUModule.ArenaCenterXZ;
            var facing = SdkMath.FacingBetween(srcPos, target.PosXZ);
            if (target.EntityId != world.Player.EntityId && world.Player.Role != JobRole.Tank)
            {
                sink.SubmitHazard(SdkHazardSpec.Rect(srcPos, facing, 40f, 3.5f, world.NowSec, _mistralEndSec, certainty: SdkHazardCertainty.AllyOwnedDynamic, ownerEntityId: target.EntityId, id: 110740u));
            }
        }

        if (_mesohighSourceId != 0UL && world.NowSec <= _mesohighEndSec
            && world.TryFindActor(_mesohighSourceId, out var src) && world.TryFindActor(_mesohighTargetId, out var dst))
        {
            sink.SubmitRadarMarker(new SdkRadarMarkerSpec
            {
                Id = 110810u,
                Kind = SdkRadarMarkerKind.LineLink,
                PosXZ = src.PosXZ,
                SecondaryXZ = dst.PosXZ,
                Label = "MESO"
            });

            if (world.Player.EntityId != _mesohighTargetId)
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(dst.PosXZ, 3.5f, world.NowSec, _mesohighEndSec, SdkHazardCertainty.AllyOwnedDynamic, dst.EntityId, 110811u));
            }
        }
    }
}

/// <summary>
/// P2 伊弗利特灼热风（SearingWind 14y 禁区）组件。
/// </summary>
internal sealed class UwuSearingWindComponent : EncounterComponent
{
    private ulong _carrierId;
    private float _expireSec;

    /// <summary>构造灼热风组件。</summary>
    public UwuSearingWindComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _carrierId = 0UL;
        _expireSec = 0f;
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == (uint)UWUModule.Sid.SearingWind)
        {
            _carrierId = actor.EntityId;
            _expireSec = nowSec + MathF.Max(6f, status.RemainingSec);
        }
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == (uint)UWUModule.Sid.SearingWind && actor.EntityId == _carrierId)
            _carrierId = 0UL;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_carrierId == 0UL || world.NowSec > _expireSec || !world.TryFindActor(_carrierId, out var carrier))
            return;

        if (_carrierId != world.Player.EntityId)
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(carrier.PosXZ, 14.0f, world.NowSec, _expireSec, SdkHazardCertainty.AllyOwnedDynamic, _carrierId, 111000u, dangerWeight: 4.0f));
        }
        else
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = 111001u,
                StatusId = (uint)UWUModule.Sid.SearingWind,
                AffectedPartyMask = world.PlayerSlot >= 0 ? PartyBitMask.FromSlot(world.PlayerSlot) : PartyBitMask.All8,
                RadiusYalms = 14.0f,
                ResolveAtSec = _expireSec,
                RequiresSpread = true
            });
        }
    }
}

/// <summary>
/// P2 伊弗利特烈焰冲锋（含觉醒十字冲锋）组件。
/// </summary>
internal sealed class UwuCrimsonCycloneComponent : EncounterComponent
{
    private readonly Vector2[] _origins = new Vector2[4];
    private readonly float[] _facings = new float[4];
    private readonly float[] _endSec = new float[4];
    private readonly ulong[] _ids = new ulong[4];
    private int _count;

    /// <summary>构造烈焰冲锋组件。</summary>
    public UwuCrimsonCycloneComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset() => _count = 0;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != (uint)UWUModule.Aid.CrimsonCyclone || _count >= _origins.Length)
            return;

        _ids[_count] = caster.EntityId;
        _origins[_count] = caster.PosXZ;
        _facings[_count] = cast.RotationRad;
        _endSec[_count] = cast.EndSec > nowSec ? cast.EndSec : nowSec + 3.0f;
        _count++;
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != (uint)UWUModule.Aid.CrimsonCyclone)
            return;

        for (var i = _count - 1; i >= 0; i--)
        {
            if (_ids[i] == caster.EntityId)
            {
                var rem = _count - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_ids, i + 1, _ids, i, rem);
                    Array.Copy(_origins, i + 1, _origins, i, rem);
                    Array.Copy(_facings, i + 1, _facings, i, rem);
                    Array.Copy(_endSec, i + 1, _endSec, i, rem);
                }
                _count--;
                break;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var ifritAwoken = (Blackboard.GetInt64(UWUModule.AwokenMaskKey) & 2L) != 0L;
        for (var i = 0; i < _count; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Rect(_origins[i], _facings[i], 49f, 9f, world.NowSec, _endSec[i], ownerEntityId: _ids[i], id: 111030u + (uint)i, dangerWeight: 4.5f));
            if (ifritAwoken)
            {
                sink.SubmitHazard(SdkHazardSpec.Cross(UWUModule.ArenaCenterXZ, _facings[i], 49f, 5f, _endSec[i], _endSec[i] + 1.4f, id: 111040u + (uint)i, dangerWeight: 4.0f));
            }
        }
    }
}

/// <summary>
/// 伊弗利特/究极神兵地火喷发（EruptionAOE 8y 追击连爆）组件。
/// </summary>
internal sealed class UwuEruptionChaserComponent : EncounterComponent
{
    private readonly Vector2[] _origins = new Vector2[16];
    private readonly float[] _endSec = new float[16];
    private int _count;

    /// <summary>构造地火喷发组件。</summary>
    public UwuEruptionChaserComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset() => _count = 0;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != (uint)UWUModule.Aid.EruptionAOE || _count >= _origins.Length)
            return;

        _origins[_count] = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
        _endSec[_count] = cast.EndSec > nowSec ? cast.EndSec : nowSec + 3.0f;
        _count++;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec > _endSec[i] + 0.15f)
            {
                var rem = _count - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_origins, i + 1, _origins, i, rem);
                    Array.Copy(_endSec, i + 1, _endSec, i, rem);
                }
                _count--;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(_origins[i], 8.0f, world.NowSec, _endSec[i], id: 110980u + (uint)i, dangerWeight: 3.0f, isTrailingWave: true));
        }

        if (_count > 0)
        {
            var last = _origins[_count - 1];
            var dir = SdkMath.NormalizeOrDefault(world.Player.PosXZ - last, new Vector2(1f, 0f));
            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = 110989u,
                OriginXZ = last,
                DirectionXZ = dir,
                RadiusYalms = 8.0f,
                StepDistanceYalms = 4.0f,
                IntervalSec = 1.2f,
                FirstHitAtSec = _endSec[_count - 1],
                RemainingSteps = 3
            });
        }
    }
}

/// <summary>
/// P3 泰坦三连土石流（含觉醒二段夹缝补刀）组件。
/// </summary>
internal sealed class UwuTitanLandslideComponent : EncounterComponent
{
    private readonly Vector2[] _origins = new Vector2[12];
    private readonly float[] _facings = new float[12];
    private readonly float[] _startSec = new float[12];
    private readonly float[] _endSec = new float[12];
    private int _count;

    /// <summary>构造泰坦土石流组件。</summary>
    public UwuTitanLandslideComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset() => _count = 0;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)UWUModule.Aid.LandslideBoss
            or (uint)UWUModule.Aid.LandslideHelper
            or (uint)UWUModule.Aid.LandslideBossAwakened
            or (uint)UWUModule.Aid.LandslideHelperAwakened)
        {
            var end = cast.EndSec > nowSec ? cast.EndSec : nowSec + 2.2f;
            AddLine(caster.PosXZ, cast.RotationRad, nowSec, end);

            var titanAwoken = (Blackboard.GetInt64(UWUModule.AwokenMaskKey) & 4L) != 0L;
            if (titanAwoken && cast.ActionId == (uint)UWUModule.Aid.LandslideBossAwakened)
            {
                // 觉醒二段偏移 ±22.5° 夹缝补刀
                AddLine(caster.PosXZ, SdkMath.NormalizeSignedAngle(cast.RotationRad + (MathF.PI / 8f)), end, end + 2.0f);
                AddLine(caster.PosXZ, SdkMath.NormalizeSignedAngle(cast.RotationRad - (MathF.PI / 8f)), end, end + 2.0f);
            }
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec > _endSec[i] + 0.15f)
            {
                var rem = _count - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_origins, i + 1, _origins, i, rem);
                    Array.Copy(_facings, i + 1, _facings, i, rem);
                    Array.Copy(_startSec, i + 1, _startSec, i, rem);
                    Array.Copy(_endSec, i + 1, _endSec, i, rem);
                }
                _count--;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Rect(_origins[i], _facings[i], 44.55f, 3.0f, _startSec[i], _endSec[i], id: 111190u + (uint)i, dangerWeight: 5.0f));
        }
    }

    private void AddLine(Vector2 origin, float facing, float startSec, float endSec)
    {
        if (_count >= _origins.Length)
            return;
        _origins[_count] = origin;
        _facings[_count] = facing;
        _startSec[_count] = startSec;
        _endSec[_count] = endSec;
        _count++;
    }
}

/// <summary>
/// P3 泰坦三连石牢优先队列组件（<see cref="SdkSlotAssignmentMode.PriorityQueue"/>）：
/// 监听 <c>RockThrowBoss</c>/<c>RockThrowHelper</c> 3 名点名玩家，按职业位优先级沿泰坦轴线分配 3 个连爆槽位并提交强制 <see cref="SdkGoalKind.SoakDisk"/>。
/// </summary>
internal sealed class UwuTitanGaolsComponent : EncounterComponent
{
    private readonly ulong[] _targetIds = new ulong[3];
    private readonly int[] _targetSlots = new int[3];
    private int _targetCount;
    private float _fettersAtSec;
    private bool _inFetters;

    /// <summary>构造泰坦石牢优先队列组件。</summary>
    public UwuTitanGaolsComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _targetCount = 0;
        _fettersAtSec = 0f;
        _inFetters = false;
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)UWUModule.Aid.RockThrowBoss or (uint)UWUModule.Aid.RockThrowHelper)
        {
            if (cast.TargetEntityId != 0UL && _targetCount < 3)
            {
                for (var i = 0; i < _targetCount; i++)
                {
                    if (_targetIds[i] == cast.TargetEntityId)
                        return;
                }
                _targetIds[_targetCount] = cast.TargetEntityId;
                _targetSlots[_targetCount] = _targetCount;
                _targetCount++;
                _fettersAtSec = nowSec + 4.8f;
                _inFetters = false;
                Blackboard.SetInt64("uwu_gaol_count", _targetCount);
            }
        }
        else if (cast.ActionId == (uint)UWUModule.Aid.FreefireGaol)
        {
            _targetCount = 0;
            _inFetters = false;
        }
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == (uint)UWUModule.Sid.Fetters)
            _inFetters = true;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_targetCount > 0 && world.NowSec > _fettersAtSec + 10.0f)
        {
            _targetCount = 0;
            _inFetters = false;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_targetCount == 0)
            return;

        if (_inFetters)
        {
            for (var i = 0; i < _targetCount; i++)
            {
                if (_targetIds[i] != world.Player.EntityId && world.TryFindActor(_targetIds[i], out var target))
                {
                    sink.SubmitHazard(SdkHazardSpec.Circle(target.PosXZ, 6.0f, world.NowSec, world.NowSec + 4.0f, SdkHazardCertainty.AllyOwnedDynamic, target.EntityId, 111180u + (uint)i, dangerWeight: 4.0f));
                }
            }
            return;
        }

        // 计算泰坦轴线（泰坦位置指向中心）上的 3 个等距石牢连爆槽位：+6.7y / 0 / -6.7y
        var titanPos = UWUModule.TryFindByOid(in world, UWUModule.Oid.Titan, out var titan)
            ? titan.PosXZ
            : UWUModule.ArenaCenterXZ + new Vector2(0f, -15f);
        var toBoss = SdkMath.NormalizeOrDefault(titanPos - UWUModule.ArenaCenterXZ, new Vector2(0f, -1f));

        // 按 p3.gaol_priority（PartySlotOrder / H1MTSTD1D2D3D4H2 / DpsFirst_D1D2D3D4）排序 3 名点名者（零堆分配）。
        var strategy = Module.ActiveStrategy;
        var isGame8Priority = strategy.IsOption(UWUModule.OptP3GaolPriority, "H1MTSTD1D2D3D4H2");
        var isDpsFirst = strategy.IsOption(UWUModule.OptP3GaolPriority, "DpsFirst_D1D2D3D4");

        Span<ulong> ordered = stackalloc ulong[3];
        Span<int> orderedPartySlots = stackalloc int[3];
        Span<int> orderedRanks = stackalloc int[3];
        Span<PartyPosition> orderedPositions = stackalloc PartyPosition[3];
        for (var i = 0; i < _targetCount; i++)
        {
            ordered[i] = _targetIds[i];
            var pSlot = world.TryFindPartySlot(_targetIds[i], out var s) ? s : i;
            orderedPartySlots[i] = pSlot;
            var pPos = world.GetEntityPartyPosition(_targetIds[i]);
            if (pPos == PartyPosition.None)
                pPos = world.GetPartyPosition(pSlot);
            orderedPositions[i] = pPos;
            orderedRanks[i] = ResolveGaolRank(pPos, pSlot, isGame8Priority, isDpsFirst);
        }
        for (var i = 1; i < _targetCount; i++)
        {
            var keyId = ordered[i];
            var keySlot = orderedPartySlots[i];
            var keyRank = orderedRanks[i];
            var keyPos = orderedPositions[i];
            var j = i - 1;
            while (j >= 0 && (orderedRanks[j] > keyRank || (orderedRanks[j] == keyRank && orderedPartySlots[j] > keySlot)))
            {
                ordered[j + 1] = ordered[j];
                orderedPartySlots[j + 1] = orderedPartySlots[j];
                orderedRanks[j + 1] = orderedRanks[j];
                orderedPositions[j + 1] = orderedPositions[j];
                j--;
            }
            ordered[j + 1] = keyId;
            orderedPartySlots[j + 1] = keySlot;
            orderedRanks[j + 1] = keyRank;
            orderedPositions[j + 1] = keyPos;
        }

        var slots = default(SdkSlotBuffer8);
        var allowedMask = PartyBitMask.Empty;
        var myOrder = -1;
        for (var i = 0; i < _targetCount; i++)
        {
            var anchor = UWUModule.ArenaCenterXZ + (toBoss * (6.7f * (1 - i)));
            var affinity = i == 0
                ? SlotUptimeAffinity.MeleeMaxUptime
                : (i == 1 ? SlotUptimeAffinity.CasterLowMove : SlotUptimeAffinity.OuterBait);
            slots[i] = new SdkSlotCandidate
            {
                SlotIndex = (byte)i,
                AnchorXZ = anchor,
                CoreRadiusYalms = 1.2f,
                PreferredPosition = orderedPositions[i],
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true,
                UptimeAffinity = affinity
            };
            allowedMask = allowedMask.With(orderedPartySlots[i]);
            if (ordered[i] == world.Player.EntityId)
                myOrder = i;
        }

        sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
        {
            RuleId = (uint)UWUModule.Aid.RockThrowBoss,
            StageIndex = 0,
            Mode = SdkSlotAssignmentMode.PriorityQueue,
            SlotCount = (byte)_targetCount,
            Slots = slots,
            ResolveAtSec = _fettersAtSec,
            AllowedPartyMask = allowedMask
        });

        if (myOrder >= 0)
        {
            var myAnchor = slots[myOrder].AnchorXZ;
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.SoakDisk,
                TargetXZ = myAnchor,
                RadiusYalms = 1.0f,
                Weight = 16.0f,
                StartSec = world.NowSec,
                EndSec = _fettersAtSec,
                DeadbandYalms = 0.25f,
                IsMandatory = true
            });
        }
    }

    private static int ResolveGaolRank(PartyPosition pos, int fallbackSlot, bool isGame8Priority, bool isDpsFirst)
    {
        if (!isGame8Priority && !isDpsFirst)
            return fallbackSlot;

        if (pos == PartyPosition.None)
            return fallbackSlot;

        if (isDpsFirst)
        {
            return pos switch
            {
                PartyPosition.D1 => 0,
                PartyPosition.D2 => 1,
                PartyPosition.D3 => 2,
                PartyPosition.D4 => 3,
                PartyPosition.H1 => 4,
                PartyPosition.H2 => 5,
                PartyPosition.ST => 6,
                PartyPosition.MT => 7,
                _ => fallbackSlot
            };
        }

        return pos switch
        {
            PartyPosition.H1 => 0,
            PartyPosition.MT => 1,
            PartyPosition.ST => 2,
            PartyPosition.D1 => 3,
            PartyPosition.D2 => 4,
            PartyPosition.D3 => 5,
            PartyPosition.D4 => 6,
            PartyPosition.H2 => 7,
            _ => fallbackSlot
        };
    }
}

/// <summary>
/// P4 究极神兵追击（Predation）与爆击（Annihilation）综合组件。
/// </summary>
internal sealed class UwuPredationAnnihilationComponent : EncounterComponent
{
    private readonly Vector2[] _rectOrigins = new Vector2[8];
    private readonly float[] _rectFacings = new float[8];
    private readonly float[] _rectHalfWidths = new float[8];
    private readonly float[] _rectEndSec = new float[8];
    private int _rectCount;

    private bool _ceruleumActive;
    private Vector2 _ceruleumOrigin;
    private float _ceruleumEndSec;

    /// <summary>构造追击与爆击组件。</summary>
    public UwuPredationAnnihilationComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _rectCount = 0;
        _ceruleumActive = false;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        switch (cast.ActionId)
        {
            case (uint)UWUModule.Aid.LandslideUltima:
            case (uint)UWUModule.Aid.LandslideUltimaHelper:
                AddRect(caster.PosXZ, cast.RotationRad, 3.0f, cast.EndSec > nowSec ? cast.EndSec : nowSec + 2.2f);
                break;
            case (uint)UWUModule.Aid.CrimsonCyclone:
                AddRect(caster.PosXZ, cast.RotationRad, 9.0f, cast.EndSec > nowSec ? cast.EndSec : nowSec + 3.0f);
                break;
            case (uint)UWUModule.Aid.UltimatePredation:
                _ceruleumActive = true;
                _ceruleumOrigin = caster.PosXZ;
                _ceruleumEndSec = nowSec + 8.0f;
                break;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)UWUModule.Aid.CeruleumVent)
            _ceruleumActive = false;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_ceruleumActive && world.NowSec > _ceruleumEndSec + 0.2f)
            _ceruleumActive = false;

        for (var i = _rectCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _rectEndSec[i] + 0.15f)
            {
                var rem = _rectCount - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_rectOrigins, i + 1, _rectOrigins, i, rem);
                    Array.Copy(_rectFacings, i + 1, _rectFacings, i, rem);
                    Array.Copy(_rectHalfWidths, i + 1, _rectHalfWidths, i, rem);
                    Array.Copy(_rectEndSec, i + 1, _rectEndSec, i, rem);
                }
                _rectCount--;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_ceruleumActive)
            sink.SubmitHazard(SdkHazardSpec.Circle(_ceruleumOrigin, 14.0f, world.NowSec, _ceruleumEndSec, id: 111320u, dangerWeight: 4.0f));

        for (var i = 0; i < _rectCount; i++)
            sink.SubmitHazard(SdkHazardSpec.Rect(_rectOrigins[i], _rectFacings[i], 46f, _rectHalfWidths[i], world.NowSec, _rectEndSec[i], id: 111340u + (uint)i, dangerWeight: 4.5f));
    }

    private void AddRect(Vector2 origin, float facing, float halfWidth, float endSec)
    {
        if (_rectCount >= _rectOrigins.Length)
            return;
        _rectOrigins[_rectCount] = origin;
        _rectFacings[_rectCount] = facing;
        _rectHalfWidths[_rectCount] = halfWidth;
        _rectEndSec[_rectCount] = endSec;
        _rectCount++;
    }
}

/// <summary>
/// P5 究极乱击（Ultimate Suppression）组件：
/// 申报 <see cref="SdkSprintPriority.MandatoryHard"/> 疾跑窗，并追踪光柱穿尾连爆、魔导激光、大扇形与撞球分摊。
/// </summary>
internal sealed class UwuUltimateSuppressionComponent : EncounterComponent
{
    private readonly Vector2[] _pillars = new Vector2[8];
    private readonly float[] _pillarEndSec = new float[8];
    private int _pillarCount;

    private readonly Vector2[] _lasers = new Vector2[4];
    private readonly float[] _laserFacing = new float[4];
    private readonly float[] _laserEndSec = new float[4];
    private int _laserCount;

    private bool _mistralConeActive;
    private Vector2 _mistralConeOrigin;
    private float _mistralConeFacing;
    private float _mistralConeEndSec;
    private float _suppressionStartSec;

    /// <summary>构造究极乱击组件。</summary>
    public UwuUltimateSuppressionComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _pillarCount = 0;
        _laserCount = 0;
        _mistralConeActive = false;
        _suppressionStartSec = 0f;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        switch (cast.ActionId)
        {
            case (uint)UWUModule.Aid.UltimateSuppression:
                _suppressionStartSec = nowSec;
                break;
            case (uint)UWUModule.Aid.LightPillarAOE when _pillarCount < _pillars.Length:
                _pillars[_pillarCount] = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
                _pillarEndSec[_pillarCount] = cast.EndSec > nowSec ? cast.EndSec : nowSec + 1.0f;
                _pillarCount++;
                break;
            case (uint)UWUModule.Aid.AetherochemicalLaserCenter:
            case (uint)UWUModule.Aid.AetherochemicalLaserRight:
            case (uint)UWUModule.Aid.AetherochemicalLaserLeft:
                if (_laserCount < _lasers.Length)
                {
                    _lasers[_laserCount] = caster.PosXZ;
                    _laserFacing[_laserCount] = cast.RotationRad;
                    _laserEndSec[_laserCount] = cast.EndSec > nowSec ? cast.EndSec : nowSec + 3.0f;
                    _laserCount++;
                }
                break;
            case (uint)UWUModule.Aid.MistralSongCone:
                _mistralConeActive = true;
                _mistralConeOrigin = caster.PosXZ;
                _mistralConeFacing = cast.RotationRad;
                _mistralConeEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 2.0f;
                break;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_suppressionStartSec <= 0f)
            _suppressionStartSec = world.NowSec;

        if (_mistralConeActive && world.NowSec > _mistralConeEndSec + 0.15f)
            _mistralConeActive = false;

        for (var i = _pillarCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _pillarEndSec[i] + 0.15f)
            {
                var rem = _pillarCount - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_pillars, i + 1, _pillars, i, rem);
                    Array.Copy(_pillarEndSec, i + 1, _pillarEndSec, i, rem);
                }
                _pillarCount--;
            }
        }

        for (var i = _laserCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _laserEndSec[i] + 0.15f)
            {
                var rem = _laserCount - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_lasers, i + 1, _lasers, i, rem);
                    Array.Copy(_laserFacing, i + 1, _laserFacing, i, rem);
                    Array.Copy(_laserEndSec, i + 1, _laserEndSec, i, rem);
                }
                _laserCount--;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (world.NowSec <= _suppressionStartSec + 16.0f)
        {
            sink.SubmitSprintWindow(new SdkSprintWindowSpec
            {
                WindowId = 115970u,
                Priority = SdkSprintPriority.MandatoryHard,
                StartSec = _suppressionStartSec,
                EndSec = _suppressionStartSec + 12.0f,
                MinDistanceYalms = 20.0f,
                ReasonCode = "uwu_suppression"
            });
        }

        for (var i = 0; i < _pillarCount; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(_pillars[i], 3.2f, world.NowSec, _pillarEndSec[i], id: 111390u + (uint)i, dangerWeight: 4.0f, isTrailingWave: true));
        }

        if (_pillarCount > 0)
        {
            var last = _pillars[_pillarCount - 1];
            var dir = SdkMath.NormalizeOrDefault(world.Player.PosXZ - last, new Vector2(1f, 0f));
            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = 111399u,
                OriginXZ = last,
                DirectionXZ = dir,
                RadiusYalms = 3.2f,
                StepDistanceYalms = 3.0f,
                IntervalSec = 0.8f,
                FirstHitAtSec = _pillarEndSec[_pillarCount - 1],
                RemainingSteps = 4
            });
        }

        for (var i = 0; i < _laserCount; i++)
            sink.SubmitHazard(SdkHazardSpec.Rect(_lasers[i], _laserFacing[i], 46f, 4f, world.NowSec, _laserEndSec[i], id: 111400u + (uint)i, dangerWeight: 5.0f));

        if (_mistralConeActive)
            sink.SubmitHazard(SdkHazardSpec.Cone(_mistralConeOrigin, _mistralConeFacing, 21.7f, 75f * (MathF.PI / 180f), world.NowSec, _mistralConeEndSec, id: 111500u, dangerWeight: 4.5f));

        // 乱击八方分散构型（p4.suppression_spread: ClockSpread / RoleSplit_NS / CounterClockSpread）+ SlotUptimeAffinity。
        if (world.NowSec <= _suppressionStartSec + 16.0f)
        {
            var strategy = Module.ActiveStrategy;
            var isRoleSplit = strategy.IsOption(UWUModule.OptP4SuppressionSpread, "RoleSplit_NS");
            var isCcw = strategy.IsOption(UWUModule.OptP4SuppressionSpread, "CounterClockSpread");
            var roleOrder = strategy.RolePriorityOrder;
            var cwSign = isCcw ? -1f : 1f;
            var spreadSlots = default(SdkSlotBuffer8);

            for (var i = 0; i < 8; i++)
            {
                var pref = roleOrder[i];
                var isSupport = pref is PartyPosition.MT or PartyPosition.ST or PartyPosition.H1 or PartyPosition.H2;
                var isMeleeOrTank = pref is PartyPosition.MT or PartyPosition.ST or PartyPosition.D1 or PartyPosition.D2;

                Vector2 anchor;
                if (isRoleSplit)
                {
                    var laneIdx = isSupport
                        ? (pref switch { PartyPosition.MT => 0, PartyPosition.ST => 1, PartyPosition.H1 => 2, _ => 3 })
                        : (pref switch { PartyPosition.D1 => 0, PartyPosition.D2 => 1, PartyPosition.D4 => 2, _ => 3 });
                    var xOff = (laneIdx - 1.5f) * 6.5f;
                    var zOff = isSupport ? -10.5f : (pref == PartyPosition.D3 ? 15.5f : 10.5f);
                    anchor = UWUModule.ArenaCenterXZ + new Vector2(xOff, zOff);
                }
                else
                {
                    var angle = i * (MathF.PI * 0.25f) * cwSign;
                    var radius = isMeleeOrTank ? 8.5f : (pref == PartyPosition.D3 ? 16.5f : 12.5f);
                    anchor = UWUModule.ArenaCenterXZ + (SdkMath.DirectionFromFacing(angle) * radius);
                }

                var affinity = isMeleeOrTank
                    ? SlotUptimeAffinity.MeleeMaxUptime
                    : (pref == PartyPosition.D3 ? SlotUptimeAffinity.OuterBait : SlotUptimeAffinity.CasterLowMove);

                spreadSlots[i] = new SdkSlotCandidate
                {
                    SlotIndex = (byte)i,
                    AnchorXZ = anchor,
                    CoreRadiusYalms = 2.0f,
                    PairGroupId = (byte)(isSupport ? 1 : 2),
                    PreferredPosition = pref,
                    AllowedPositions = PartyPositionMask.All,
                    IsVitalSlot = true,
                    UptimeAffinity = affinity
                };
            }

            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = (uint)UWUModule.Aid.UltimateSuppression,
                StageIndex = 0,
                Mode = SdkSlotAssignmentMode.PriorityQueue,
                SlotCount = 8,
                Slots = spreadSlots,
                ResolveAtSec = _suppressionStartSec + 10.0f,
                AllowedPartyMask = PartyBitMask.All8
            });
        }
    }
}
