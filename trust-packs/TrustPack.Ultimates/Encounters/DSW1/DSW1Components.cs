using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// DSW1 超次元斩（Hyperdimensional Slash）4 线引导与次元裂隙（9y 禁区）组件。
/// </summary>
internal sealed class Dsw1HyperdimensionalSlashComponent : EncounterComponent
{
    private readonly ulong[] _iconTargets = new ulong[4];
    private int _iconCount;
    private float _resolveSec;

    /// <summary>构造超次元斩组件。</summary>
    public Dsw1HyperdimensionalSlashComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _iconCount = 0;
        _resolveSec = 0f;
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (iconId != (uint)DSW1Module.IconId.HyperdimensionalSlash || _iconCount >= _iconTargets.Length)
            return;

        _iconTargets[_iconCount++] = targetEntityId != 0UL ? targetEntityId : actor.EntityId;
        _resolveSec = nowSec + 5.5f;
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)DSW1Module.Aid.HyperdimensionalSlashAOEIcon)
            _iconCount = 0;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_iconCount > 0 && world.NowSec > _resolveSec + 0.3f)
            _iconCount = 0;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        // 次元裂隙（AetherialTear 9y 禁区，从跨阶段持久黑板读取）
        var tears = default(SpatialMarkerBuffer8);
        var tearCount = Blackboard.GetSpatialsByTag(DSW1Module.TearTag, tears);
        for (var i = 0; i < tearCount; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(tears[i].PosXZ, 9.0f, world.NowSec, world.NowSec + 10.0f, ownerEntityId: tears[i].EntityId, id: 253040u + (uint)i, dangerWeight: 4.5f));
        }

        if (_iconCount == 0)
            return;

        var origin = DSW1Module.ArenaCenterXZ;
        for (var i = 0; i < world.Actors.Length; i++)
        {
            if (world.Actors[i].DataId == (uint)DSW1Module.Oid.SerGrinnaux)
            {
                origin = world.Actors[i].PosXZ;
                break;
            }
        }

        for (var i = 0; i < _iconCount; i++)
        {
            var tid = _iconTargets[i];
            if (tid == world.Player.EntityId || !world.TryFindActor(tid, out var target))
                continue;

            var facing = SdkMath.FacingBetween(origin, target.PosXZ);
            sink.SubmitHazard(SdkHazardSpec.Rect(origin, facing, 70f, 4f, world.NowSec, _resolveSec, certainty: SdkHazardCertainty.AllyOwnedDynamic, ownerEntityId: tid, id: 253030u + (uint)i, dangerWeight: 4.5f));
        }
    }
}

/// <summary>
/// DSW1 闪光剑（Shining Blade）冲锋与 9y 闪光爆裂连爆组件。
/// </summary>
internal sealed class Dsw1ShiningBladeComponent : EncounterComponent
{
    private readonly Vector2[] _flares = new Vector2[12];
    private readonly float[] _flareEndSec = new float[12];
    private int _flareCount;

    /// <summary>构造闪光剑组件。</summary>
    public Dsw1ShiningBladeComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset() => _flareCount = 0;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)DSW1Module.Aid.BrightFlare && _flareCount < _flares.Length)
        {
            _flares[_flareCount] = caster.PosXZ;
            _flareEndSec[_flareCount] = cast.EndSec > nowSec ? cast.EndSec : nowSec + 1.0f;
            _flareCount++;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)DSW1Module.Aid.ShiningBlade && _flareCount + 3 <= _flares.Length)
        {
            var start = caster.PosXZ;
            var end = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : start;
            var mid = (start + end) * 0.5f;
            _flares[_flareCount] = start; _flareEndSec[_flareCount++] = nowSec + 3.0f;
            _flares[_flareCount] = mid; _flareEndSec[_flareCount++] = nowSec + 3.6f;
            _flares[_flareCount] = end; _flareEndSec[_flareCount++] = nowSec + 4.2f;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _flareCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _flareEndSec[i] + 0.15f)
            {
                var rem = _flareCount - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_flares, i + 1, _flares, i, rem);
                    Array.Copy(_flareEndSec, i + 1, _flareEndSec, i, rem);
                }
                _flareCount--;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _flareCount; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(_flares[i], 9.0f, world.NowSec, _flareEndSec[i], id: 252950u + (uint)i, dangerWeight: 4.5f, isTrailingWave: true));
        }

        if (_flareCount >= 2)
        {
            var dir = SdkMath.NormalizeOrDefault(_flares[1] - _flares[0], new Vector2(1f, 0f));
            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = 252959u,
                OriginXZ = _flares[0],
                DirectionXZ = dir,
                RadiusYalms = 9.0f,
                StepDistanceYalms = Vector2.Distance(_flares[0], _flares[1]),
                IntervalSec = 0.6f,
                FirstHitAtSec = _flareEndSec[0],
                RemainingSteps = _flareCount
            });
        }
    }
}

/// <summary>
/// DSW1 苍天之炎（Heavensflame）PlayStation 四对符号配对与 32y 锁链拉断组件。
/// </summary>
internal sealed class Dsw1HeavensflameComponent : EncounterComponent
{
    private readonly SdkPairSymbol[] _symbolBySlot = new SdkPairSymbol[8];
    private readonly ulong[] _tetherSource = new ulong[4];
    private readonly ulong[] _tetherTarget = new ulong[4];
    private int _tetherCount;
    private float _resolveSec;
    private bool _active;

    /// <summary>构造苍天之炎组件。</summary>
    public Dsw1HeavensflameComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_symbolBySlot, 0, 8);
        _tetherCount = 0;
        _resolveSec = 0f;
        _active = false;
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        var sym = iconId switch
        {
            (uint)DSW1Module.IconId.HeavensflameCircle => SdkPairSymbol.Circle,
            (uint)DSW1Module.IconId.HeavensflameTriangle => SdkPairSymbol.Triangle,
            (uint)DSW1Module.IconId.HeavensflameSquare => SdkPairSymbol.Square,
            (uint)DSW1Module.IconId.HeavensflameCross => SdkPairSymbol.Cross,
            _ => SdkPairSymbol.None
        };
        if (sym == SdkPairSymbol.None)
            return;

        var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
        if ((uint)slot < 8u)
        {
            _symbolBySlot[slot] = sym;
            _active = true;
            _resolveSec = nowSec + 7.0f;
        }
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId == (uint)DSW1Module.TetherId.Heavensflame && _tetherCount < _tetherSource.Length)
        {
            _tetherSource[_tetherCount] = source.EntityId;
            _tetherTarget[_tetherCount] = tether.TargetEntityId;
            _tetherCount++;
            _active = true;
            _resolveSec = nowSec + 7.0f;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)DSW1Module.Aid.HeavensflameAOE)
        {
            _active = false;
            _tetherCount = 0;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active || world.NowSec > _resolveSec + 0.3f)
            return;

        var slots = default(SdkSlotBuffer8);
        for (var i = 0; i < 8; i++)
        {
            var angle = i * (MathF.PI * 0.25f);
            var dir = SdkMath.DirectionFromFacing(angle);
            slots[i] = new SdkSlotCandidate
            {
                SlotIndex = (byte)i,
                AnchorXZ = DSW1Module.ArenaCenterXZ + (dir * 18.0f),
                CoreRadiusYalms = 1.5f,
                Symbol = (SdkPairSymbol)((i % 4) + 1),
                PairGroupId = (byte)(i % 4),
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true
            };
        }

        sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
        {
            RuleId = (uint)DSW1Module.Aid.Heavensflame,
            Mode = SdkSlotAssignmentMode.SymbolPairing,
            SlotCount = 8,
            Slots = slots,
            ResolveAtSec = _resolveSec,
            AllowedPartyMask = PartyBitMask.All8
        });

        for (var i = 0; i < _tetherCount; i++)
        {
            if (_tetherSource[i] != world.Player.EntityId && _tetherTarget[i] != world.Player.EntityId)
                continue;

            var partnerId = _tetherSource[i] == world.Player.EntityId ? _tetherTarget[i] : _tetherSource[i];
            if (world.TryFindActor(partnerId, out var partner))
            {
                sink.SubmitCoupledBand(new SdkCoupledBandSpec
                {
                    RuleId = 253120u,
                    Kind = SdkCoupledBandKind.PairDistanceBand,
                    PartnerEntityId = partnerId,
                    AnchorXZ = partner.PosXZ,
                    MinDistanceYalms = 30.0f,
                    StartSec = world.NowSec,
                    EndSec = _resolveSec,
                    Weight = 10.0f
                });
            }
        }
    }
}
