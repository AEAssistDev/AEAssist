using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// DMU 跨阶段黑板持久追踪器（<see cref="KeepOnPhaseChange"/> = <c>true</c>）：
/// 持久记录真伪状态（P1 火环 / P4 Grand Cross NeoExdeath &amp; Chaos 真假）与元素水晶/元素塔空间地标至 <see cref="EncounterBlackboard"/>。
/// </summary>
internal sealed class DmuCrossPhaseTracker : EncounterComponent
{
    /// <summary>黑板空间地标标签：元素水晶/元素塔。</summary>
    public const string ElementMarkerTag = "dmu_element_marker";

    /// <summary>黑板键：P1 火环真伪标志（1=真, 2=假）。</summary>
    public static readonly ulong KeyP1FireTruth = SdkMath.Fnv1a64("dmu_p1_fire_truth");

    /// <summary>黑板键：P4 NeoExdeath 真伪标志位（每轮 1 bit，1=真）。</summary>
    public static readonly ulong KeyP4NeoTruthBits = SdkMath.Fnv1a64("dmu_p4_neo_truth_bits");

    /// <summary>黑板键：P4 Chaos 真伪标志位（每轮 1 bit，1=真）。</summary>
    public static readonly ulong KeyP4ChaosTruthBits = SdkMath.Fnv1a64("dmu_p4_chaos_truth_bits");

    /// <summary>黑板键：P4 已观测到的 Grand Cross 真伪轮次计数。</summary>
    public static readonly ulong KeyP4NeoTruthCount = SdkMath.Fnv1a64("dmu_p4_neo_truth_count");

    /// <summary>黑板键：跨阶段切换次数。</summary>
    public static readonly ulong KeyPhaseChanges = SdkMath.Fnv1a64("dmu_phase_changes");

    private int _phaseChangeCount;
    private long _neoTruthBits;
    private int _neoTruthCount;
    private long _chaosTruthBits;
    private int _chaosTruthCount;

    /// <summary>构造 DMU 跨阶段追踪器。</summary>
    public DmuCrossPhaseTracker(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>跨阶段永久保留。</summary>
    public override bool KeepOnPhaseChange => true;

    /// <summary>累计跨阶段次数。</summary>
    public int PhaseChangeCount => _phaseChangeCount;

    /// <inheritdoc />
    public override void Reset()
    {
        _phaseChangeCount = 0;
        _neoTruthBits = 0L;
        _neoTruthCount = 0;
        _chaosTruthBits = 0L;
        _chaosTruthCount = 0;
    }

    /// <inheritdoc />
    public override void OnPhaseChanged(string oldPhaseId, string newPhaseId)
    {
        _phaseChangeCount++;
        Blackboard.SetInt64(KeyPhaseChanges, _phaseChangeCount);
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (iconId == (uint)DMUModule.IconId.FireRingBlueOrb)
            Blackboard.SetInt64(KeyP1FireTruth, 1L);
        else if (iconId == (uint)DMUModule.IconId.FireRingQuestionMark)
            Blackboard.SetInt64(KeyP1FireTruth, 2L);
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId != (uint)DMUModule.Sid.TellingTruthBuff)
            return;

        if (actor.DataId == (uint)DMUModule.Oid.NeoExdeath && status.ExtraParam is 0x461 or 0x462)
        {
            if (status.ExtraParam == 0x462)
                _neoTruthBits |= 1L << (_neoTruthCount & 31);
            _neoTruthCount++;
            Blackboard.SetInt64(KeyP4NeoTruthBits, _neoTruthBits);
            Blackboard.SetInt64(KeyP4NeoTruthCount, _neoTruthCount);
        }
        else if (actor.DataId == (uint)DMUModule.Oid.ChaosP4 && status.ExtraParam is 0x45F or 0x460)
        {
            if (status.ExtraParam == 0x460)
                _chaosTruthBits |= 1L << (_chaosTruthCount & 31);
            _chaosTruthCount++;
            Blackboard.SetInt64(KeyP4ChaosTruthBits, _chaosTruthBits);
        }
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        string? label = actor.DataId switch
        {
            (uint)DMUModule.Oid.FireP3 => "FIRE",
            (uint)DMUModule.Oid.WaterP3 => "WATER",
            (uint)DMUModule.Oid.WindP3 => "WIND",
            (uint)DMUModule.Oid.FireTower => "T-FIRE",
            (uint)DMUModule.Oid.IceTower => "T-ICE",
            (uint)DMUModule.Oid.ThunderTower => "T-THDR",
            _ => null
        };
        if (label is null)
            return;

        Blackboard.UpsertSpatialByEntity(
            ElementMarkerTag,
            actor.EntityId,
            actor.DataId,
            actor.PosXZ,
            actor.FacingRad,
            Module.CurrentPhaseId,
            nowSec,
            flags: actor.DataId,
            exposeToRadar: true,
            radarLabel: label);
    }
}

/// <summary>
/// DMU P1 凯夫卡 + 雕像（Graven Image 1/2/3）综合组件：
/// 精准过滤真假冰扇/雷线、处理真伪火环分摊/分散、PulseWave 不可防击退、Gravitas 重力池、左右刀以及 TeleTrouncing 双箭头与雕像凝视。
/// </summary>
internal sealed class DmuP1GravenImageComponent : EncounterComponent
{
    private const int MaxCasts = 16;
    private static readonly Vector2 ArenaCenter = new(100f, 100f);

    private struct AoeCast
    {
        public ulong CasterId;
        public SdkHazardShape Shape;
        public Vector2 OriginXZ;
        public float FacingRad;
        public float Param1;
        public float Param2;
        public float StartSec;
        public float EndSec;
    }

    private readonly AoeCast[] _casts = new AoeCast[MaxCasts];
    private int _castCount;

    private bool _pulseKbActive;
    private Vector2 _pulseKbOriginXZ;
    private float _pulseKbEndSec;

    private int _fireMechanic; // 1=Stack, 2=Spread
    private float _fireResolveSec;

    private bool _gazeActive;
    private Vector2 _gazeOriginXZ;
    private float _gazeEndSec;

    private bool _arrowActive;
    private float _arrowDirRad;
    private float _arrowEndSec;

    /// <summary>构造 DMU P1 雕像综合组件。</summary>
    public DmuP1GravenImageComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_casts, 0, _casts.Length);
        _castCount = 0;
        _pulseKbActive = false;
        _fireMechanic = 0;
        _gazeActive = false;
        _arrowActive = false;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        var endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 5f;
        switch (cast.ActionId)
        {
            case (uint)DMUModule.Aid.BlizzardIIIBlowout:
            case (uint)DMUModule.Aid.BlizzardIIIBlowout1:
                // 仅收录真实冰扇（忽略 BlizzardIIIBlowoutFake 0xBA9B）。
                AddCast(caster.EntityId, SdkHazardShape.Cone, caster.PosXZ, cast.RotationRad, 40f, MathF.PI * 0.25f, nowSec, endSec);
                break;

            case (uint)DMUModule.Aid.ThrummingThunderIII:
            case (uint)DMUModule.Aid.ThrummingThunderIII1:
                // 仅收录真实雷线（忽略 ThrummingThunderIIIFake 0xBAA0）。
                AddCast(caster.EntityId, SdkHazardShape.Rect, caster.PosXZ, cast.RotationRad, 40f, 5f, nowSec, endSec);
                break;

            case (uint)DMUModule.Aid.RevoltingRuinIIIFirstHit:
                AddCast(caster.EntityId, SdkHazardShape.Cone, caster.PosXZ, cast.RotationRad, 100f, 75f * (MathF.PI / 180f), nowSec, endSec);
                break;

            case (uint)DMUModule.Aid.GravitationalWave:
            case (uint)DMUModule.Aid.IntemperateWill:
                AddCast(caster.EntityId, SdkHazardShape.Cone, caster.PosXZ, cast.RotationRad, 100f, MathF.PI * 0.5f, nowSec, endSec);
                break;

            case (uint)DMUModule.Aid.AveMaria:
            case (uint)DMUModule.Aid.IndolentWill:
                _gazeActive = true;
                _gazeOriginXZ = caster.PosXZ;
                _gazeEndSec = endSec;
                break;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        RemoveByCaster(caster.EntityId);
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId == (uint)DMUModule.TetherId.GravenImageTether)
        {
            _pulseKbActive = true;
            _pulseKbOriginXZ = source.PosXZ.LengthSquared() > 1f ? source.PosXZ : ArenaCenter;
            _pulseKbEndSec = nowSec + 5.1f;
        }
    }

    /// <inheritdoc />
    public override void OnUntethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId == (uint)DMUModule.TetherId.GravenImageTether)
            _pulseKbActive = false;
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (iconId == (uint)DMUModule.IconId.P1StackIcon)
        {
            _fireMechanic = 1;
            _fireResolveSec = nowSec + 5.8f;
        }
        else if (iconId == (uint)DMUModule.IconId.P1SpreadIcon)
        {
            _fireMechanic = 2;
            _fireResolveSec = nowSec + 5.8f;
        }
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (!actor.IsPlayer)
            return;

        float? dirRad = status.StatusId switch
        {
            (uint)DMUModule.Sid.TelePortentUP or (uint)DMUModule.Sid.TelePortentUP2 => MathF.PI,
            (uint)DMUModule.Sid.TelePortentDOWN or (uint)DMUModule.Sid.TelePortentDOWN2 => 0f,
            (uint)DMUModule.Sid.TelePortentLEFT or (uint)DMUModule.Sid.TelePortentLEFT2 => -MathF.PI * 0.5f,
            (uint)DMUModule.Sid.TelePortentRIGHT or (uint)DMUModule.Sid.TelePortentRIGHT2 => MathF.PI * 0.5f,
            _ => null
        };
        if (dirRad.HasValue)
        {
            _arrowActive = true;
            _arrowDirRad = dirRad.Value;
            _arrowEndSec = nowSec + MathF.Max(2f, status.RemainingSec);
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)DMUModule.Aid.FlagrantFireIIIStack or (uint)DMUModule.Aid.FlagrantFireIIISpread)
            _fireMechanic = 0;
        else if (cast.ActionId == (uint)DMUModule.Aid.PulseWave)
            _pulseKbActive = false;
        else if (cast.ActionId is (uint)DMUModule.Aid.AveMaria or (uint)DMUModule.Aid.IndolentWill)
            _gazeActive = false;
        else if (cast.ActionId == (uint)DMUModule.Aid.TeleTrouncing1)
            _arrowActive = false;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        var nowSec = world.NowSec;
        for (var i = _castCount - 1; i >= 0; i--)
        {
            if (nowSec > _casts[i].EndSec + 0.2f)
                RemoveCastAt(i);
        }

        if (_pulseKbActive && nowSec > _pulseKbEndSec + 0.2f)
            _pulseKbActive = false;
        if (_gazeActive && nowSec > _gazeEndSec + 0.2f)
            _gazeActive = false;
        if (_arrowActive && nowSec > _arrowEndSec + 0.2f)
            _arrowActive = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;

        for (var i = 0; i < _castCount; i++)
        {
            ref readonly var c = ref _casts[i];
            sink.SubmitHazard(new SdkHazardSpec
            {
                Id = (uint)(0xBA9E00 + i),
                Shape = c.Shape,
                Certainty = SdkHazardCertainty.DeterministicStatic,
                OriginXZ = c.OriginXZ,
                FacingRad = c.FacingRad,
                Param1 = c.Param1,
                Param2 = c.Param2,
                OwnerEntityId = c.CasterId,
                StartSec = c.StartSec,
                EndSec = c.EndSec,
                DangerWeight = 4f
            });
        }

        if (_pulseKbActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Knockback,
                OriginXZ = _pulseKbOriginXZ,
                DistanceYalms = 13f,
                StartSec = nowSec,
                EndSec = _pulseKbEndSec,
                IsRadial = true,
                ImmuneCanNegate = false,
                TargetPartyMask = PartyBitMask.All8
            });
        }

        if (_fireMechanic != 0)
        {
            var isLie = Blackboard.GetInt64(DmuCrossPhaseTracker.KeyP1FireTruth) == 2L;
            var actualStack = isLie ? _fireMechanic == 2 : _fireMechanic == 1;
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = actualStack ? (uint)DMUModule.Aid.FlagrantFireIIIStack : (uint)DMUModule.Aid.FlagrantFireIIISpread,
                StatusId = actualStack ? (uint)DMUModule.IconId.P1StackIcon : (uint)DMUModule.IconId.P1SpreadIcon,
                AffectedPartyMask = PartyBitMask.All8,
                RadiusYalms = actualStack ? 6f : 5f,
                ResolveAtSec = _fireResolveSec > nowSec ? _fireResolveSec : nowSec + 4f,
                RequiresStack = actualStack,
                RequiresSpread = !actualStack
            });
        }

        if (_gazeActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Gaze,
                OriginXZ = _gazeOriginXZ,
                StartSec = nowSec,
                EndSec = _gazeEndSec,
                TargetPartyMask = PartyBitMask.All8
            });
        }

        if (_arrowActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.ForcedMarch,
                OriginXZ = world.Player.PosXZ,
                DirectionRad = _arrowDirRad,
                DistanceYalms = 12f,
                StartSec = nowSec,
                EndSec = _arrowEndSec,
                TargetPartyMask = world.PlayerSlot >= 0 ? PartyBitMask.FromSlot(world.PlayerSlot) : PartyBitMask.All8
            });
        }
    }

    private void AddCast(ulong casterId, SdkHazardShape shape, Vector2 originXZ, float facingRad, float p1, float p2, float startSec, float endSec)
    {
        if (_castCount >= MaxCasts)
            return;

        _casts[_castCount++] = new AoeCast
        {
            CasterId = casterId,
            Shape = shape,
            OriginXZ = originXZ,
            FacingRad = facingRad,
            Param1 = p1,
            Param2 = p2,
            StartSec = startSec,
            EndSec = endSec
        };
    }

    private void RemoveByCaster(ulong casterId)
    {
        for (var i = _castCount - 1; i >= 0; i--)
        {
            if (_casts[i].CasterId == casterId)
                RemoveCastAt(i);
        }
    }

    private void RemoveCastAt(int index)
    {
        var rem = _castCount - index - 1;
        if (rem > 0)
            Array.Copy(_casts, index + 1, _casts, index, rem);
        _casts[--_castCount] = default;
    }
}

/// <summary>
/// DMU P2 弃世（Forsaken 8 轮踩塔）+ 三角阵（Trine）+ 毁灭之翼组件：
/// 监听 MapEffect 生成的 2 座光塔并提交 <see cref="SdkSlotAssignmentMode.RoleBalancedPairStack"/>，追踪分身锥形投影（<see cref="SdkCloneProjectionSpec"/>）与 3 波三角穿尾爆炸。
/// </summary>
internal sealed class DmuP2ForsakenComponent : EncounterComponent
{
    private static readonly Vector2 ArenaCenter = new(100f, 100f);

    private struct CloneCone
    {
        public ulong CloneId;
        public Vector2 OriginXZ;
        public float FacingRad;
        public float EndSec;
    }

    private readonly Vector2[] _towers = new Vector2[4];
    private readonly CloneCone[] _cloneCones = new CloneCone[6];
    private readonly Vector2[] _trines = new Vector2[16];
    private readonly float[] _trineEndSec = new float[16];
    private int _towerCount;
    private int _cloneConeCount;
    private int _trineCount;
    private float _towerResolveSec;
    private float _lastTrineConfirmedSec;

    /// <summary>构造 DMU P2 弃世与三角阵组件。</summary>
    public DmuP2ForsakenComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>已结算的 PathOfLight 塔轮次。</summary>
    public int CompletedTowerSets { get; private set; }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_towers, 0, _towers.Length);
        Array.Clear(_cloneCones, 0, _cloneCones.Length);
        Array.Clear(_trines, 0, _trines.Length);
        Array.Clear(_trineEndSec, 0, _trineEndSec.Length);
        _towerCount = 0;
        _cloneConeCount = 0;
        _trineCount = 0;
        _towerResolveSec = 0f;
        _lastTrineConfirmedSec = 0f;
        CompletedTowerSets = 0;
    }

    /// <inheritdoc />
    public override void OnMapEffect(in MapEffectEvent mapEffect)
    {
        if (mapEffect.Index is >= 1 and <= 8 && mapEffect.State == 0x00020001u && _towerCount < _towers.Length)
        {
            var rad = (180f - ((mapEffect.Index - 1) * 45f)) * (MathF.PI / 180f);
            _towers[_towerCount++] = ArenaCenter + (SdkMath.DirectionFromFacing(rad) * 8f);
            _towerResolveSec = mapEffect.ObservedAtSec + 10f;
        }
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId is (uint)DMUModule.Oid.YellowTriangle or (uint)DMUModule.Oid.YellowTriangle1
            && _trineCount < _trines.Length)
        {
            _trines[_trineCount] = actor.PosXZ;
            _trineEndSec[_trineCount] = nowSec + 5.7f;
            _trineCount++;
        }
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)DMUModule.Aid.AllThingsEnding or (uint)DMUModule.Aid.AllThingsEnding1
            && _cloneConeCount < _cloneCones.Length)
        {
            _cloneCones[_cloneConeCount++] = new CloneCone
            {
                CloneId = caster.EntityId,
                OriginXZ = caster.PosXZ,
                FacingRad = cast.RotationRad,
                EndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 5f
            };
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)DMUModule.Aid.ThePathOfLight)
        {
            if (_towerCount > 0)
            {
                Array.Copy(_towers, 1, _towers, 0, _towerCount - 1);
                _towers[--_towerCount] = default;
            }
            if (_towerCount == 0)
                CompletedTowerSets++;
        }
        else if (cast.ActionId == (uint)DMUModule.Aid.Trine1)
        {
            _lastTrineConfirmedSec = nowSec;
            if (_trineCount > 0)
            {
                Array.Copy(_trines, 1, _trines, 0, _trineCount - 1);
                Array.Copy(_trineEndSec, 1, _trineEndSec, 0, _trineCount - 1);
                _trineCount--;
            }
        }
        else if (cast.ActionId is (uint)DMUModule.Aid.AllThingsEnding or (uint)DMUModule.Aid.AllThingsEnding1)
        {
            _cloneConeCount = 0;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        var nowSec = world.NowSec;
        for (var i = _cloneConeCount - 1; i >= 0; i--)
        {
            if (nowSec > _cloneCones[i].EndSec + 0.2f)
            {
                var rem = _cloneConeCount - i - 1;
                if (rem > 0)
                    Array.Copy(_cloneCones, i + 1, _cloneCones, i, rem);
                _cloneCones[--_cloneConeCount] = default;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;

        if (_towerCount > 0)
        {
            var slots = default(SdkSlotBuffer8);
            var count = Math.Min(_towerCount, 2);
            for (var i = 0; i < count; i++)
            {
                slots[i] = new SdkSlotCandidate
                {
                    SlotIndex = (byte)i,
                    AnchorXZ = _towers[i],
                    CoreRadiusYalms = 4f,
                    PairGroupId = (byte)(i + 1),
                    AllowedPositions = PartyPositionMask.All,
                    IsVitalSlot = true
                };
            }

            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = (uint)DMUModule.Aid.Forsaken,
                StageIndex = (byte)Math.Clamp(CompletedTowerSets, 0, 7),
                Mode = SdkSlotAssignmentMode.RoleBalancedPairStack,
                SlotCount = (byte)count,
                Slots = slots,
                ResolveAtSec = _towerResolveSec > nowSec ? _towerResolveSec : nowSec + 5f,
                AllowedPartyMask = PartyBitMask.All8
            });
        }

        for (var i = 0; i < _cloneConeCount; i++)
        {
            ref readonly var c = ref _cloneCones[i];
            sink.SubmitCloneProjection(new SdkCloneProjectionSpec
            {
                CloneEntityId = c.CloneId,
                OriginXZ = c.OriginXZ,
                FacingRad = c.FacingRad,
                Shape = SdkHazardShape.Cone,
                Param1 = 100f,
                Param2 = MathF.PI / 6f,
                ResolveAtSec = c.EndSec
            });

            sink.SubmitHazard(SdkHazardSpec.Cone(
                c.OriginXZ,
                c.FacingRad,
                100f,
                MathF.PI / 6f,
                nowSec,
                c.EndSec,
                id: (uint)(0xBADC00 + i),
                dangerWeight: 4f));
        }

        if (_trineCount > 0)
        {
            for (var i = 0; i < _trineCount; i++)
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    _trines[i],
                    6f,
                    nowSec,
                    _trineEndSec[i],
                    id: (uint)(0xBAE000 + i),
                    dangerWeight: 3.5f,
                    isTrailingWave: true,
                    actionEffectConfirmedAtSec: _lastTrineConfirmedSec));
            }

            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = (uint)DMUModule.Aid.Trine1,
                OriginXZ = _trines[0],
                DirectionXZ = new Vector2(1f, 0f),
                RadiusYalms = 6f,
                StepDistanceYalms = 6f,
                IntervalSec = 1.8f,
                FirstHitAtSec = _trineEndSec[0],
                RemainingSteps = Math.Min(3, _trineCount),
                ActionEffectConfirmedAtSec = _lastTrineConfirmedSec
            });
        }
    }
}
