using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// DMU P3 混沌 + 艾克斯迪司 + 凯夫卡三体阶段组件：
/// 覆盖前后/左右内爆、终极冲击波 1..8 麻将（<see cref="SdkSlotAssignmentMode.PriorityQueue"/>）、黑洞连线距离带、大巴掌与冰三持续移动（Freezing）。
/// </summary>
internal sealed class DmuP3ChaosExdeathComponent : EncounterComponent
{
    private static readonly Vector2 ArenaCenter = new(100f, 100f);

    private readonly byte[] _limitCutOrder = new byte[8];
    private bool _limitCutActive;
    private float _limitCutResolveSec;

    private bool _implosionActive;
    private Vector2 _implosionOriginXZ;
    private float _implosionFacingRad;
    private bool _implosionLongitudinal;
    private float _implosionEndSec;

    private bool _freezingActive;
    private float _freezingEndSec;

    private ulong _blackHoleTetherSourceId;
    private float _blackHoleEndSec;

    /// <summary>构造 DMU P3 三体阶段组件。</summary>
    public DmuP3ChaosExdeathComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_limitCutOrder, 0, _limitCutOrder.Length);
        _limitCutActive = false;
        _implosionActive = false;
        _freezingActive = false;
        _blackHoleTetherSourceId = 0UL;
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        byte order = iconId switch
        {
            (uint)DMUModule.IconId.OrbNumber1 => 1,
            (uint)DMUModule.IconId.OrbNumber2 => 2,
            (uint)DMUModule.IconId.OrbNumber3 => 3,
            (uint)DMUModule.IconId.OrbNumber4 => 4,
            (uint)DMUModule.IconId.OrbNumber5 => 5,
            (uint)DMUModule.IconId.OrbNumber6 => 6,
            (uint)DMUModule.IconId.OrbNumber7 => 7,
            (uint)DMUModule.IconId.OrbNumber8 => 8,
            _ => 0
        };
        if (order == 0)
            return;

        var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
        if ((uint)slot < 8u)
        {
            _limitCutOrder[slot] = order;
            _limitCutActive = true;
            _limitCutResolveSec = nowSec + 11f;
        }
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        var endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 5f;
        if (cast.ActionId is (uint)DMUModule.Aid.LongitudinalImplosion or (uint)DMUModule.Aid.LatitudinalImplosion)
        {
            _implosionActive = true;
            _implosionOriginXZ = caster.PosXZ;
            _implosionFacingRad = cast.RotationRad;
            _implosionLongitudinal = cast.ActionId == (uint)DMUModule.Aid.LongitudinalImplosion;
            _implosionEndSec = endSec;
        }
        else if (cast.ActionId == (uint)DMUModule.Aid.BlizzardIIIRaidwide)
        {
            _freezingActive = true;
            _freezingEndSec = endSec;
        }
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId == (uint)DMUModule.TetherId.BlackHoleTether)
        {
            _blackHoleTetherSourceId = source.EntityId;
            _blackHoleEndSec = nowSec + 8f;
        }
    }

    /// <inheritdoc />
    public override void OnUntethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (source.EntityId == _blackHoleTetherSourceId)
            _blackHoleTetherSourceId = 0UL;
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)DMUModule.Aid.Shockwave)
            _implosionActive = false;
        else if (cast.ActionId == (uint)DMUModule.Aid.BlizzardIIIRaidwide)
            _freezingActive = false;
        else if (cast.ActionId == (uint)DMUModule.Aid.Nothingness)
            _blackHoleTetherSourceId = 0UL;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        var nowSec = world.NowSec;
        if (_implosionActive && nowSec > _implosionEndSec + 0.25f)
            _implosionActive = false;
        if (_freezingActive && nowSec > _freezingEndSec + 0.2f)
            _freezingActive = false;
        if (_blackHoleTetherSourceId != 0UL && nowSec > _blackHoleEndSec + 0.2f)
            _blackHoleTetherSourceId = 0UL;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;
        var center = world.Arena.Shape != SdkArenaShape.Unbounded ? world.Arena.CenterXZ : ArenaCenter;

        if (_implosionActive && _implosionEndSec > nowSec)
        {
            var baseFacing = _implosionLongitudinal
                ? _implosionFacingRad
                : SdkMath.NormalizeSignedAngle(_implosionFacingRad + (MathF.PI * 0.5f));
            var impStart = MathF.Max(nowSec, _implosionEndSec - 0.5f);
            sink.SubmitHazard(SdkHazardSpec.Cone(_implosionOriginXZ, baseFacing, 40f, MathF.PI * 0.25f, impStart, _implosionEndSec, id: 0xBAFD01u, dangerWeight: 4f));
            sink.SubmitHazard(SdkHazardSpec.Cone(_implosionOriginXZ, SdkMath.NormalizeSignedAngle(baseFacing + MathF.PI), 40f, MathF.PI * 0.25f, impStart, _implosionEndSec, id: 0xBAFD02u, dangerWeight: 4f));
        }

        if (_limitCutActive)
        {
            var slots = default(SdkSlotBuffer8);
            for (var i = 0; i < 8; i++)
            {
                var ang = i * (MathF.PI * 0.25f);
                slots[i] = new SdkSlotCandidate
                {
                    SlotIndex = (byte)i,
                    AnchorXZ = center + (SdkMath.DirectionFromFacing(ang) * 14f),
                    CoreRadiusYalms = 1.5f,
                    PairGroupId = _limitCutOrder[i],
                    PreferredPosition = (PartyPosition)(i + 1),
                    AllowedPositions = PartyPositionMask.All,
                    IsVitalSlot = true
                };
            }

            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = (uint)DMUModule.Aid.UltimaBlaster,
                StageIndex = 0,
                Mode = SdkSlotAssignmentMode.PriorityQueue,
                SlotCount = 8,
                Slots = slots,
                ResolveAtSec = _limitCutResolveSec > nowSec ? _limitCutResolveSec : nowSec + 6f,
                AllowedPartyMask = PartyBitMask.All8
            });
        }

        if (_blackHoleTetherSourceId != 0UL && world.TryFindActor(_blackHoleTetherSourceId, out var bh))
        {
            sink.SubmitCoupledBand(new SdkCoupledBandSpec
            {
                RuleId = (uint)DMUModule.TetherId.BlackHoleTether,
                Kind = SdkCoupledBandKind.PairDistanceBand,
                PartnerEntityId = _blackHoleTetherSourceId,
                AnchorXZ = bh.PosXZ,
                MinDistanceYalms = 18f,
                MaxDistanceYalms = 0f,
                StartSec = nowSec,
                EndSec = _blackHoleEndSec,
                Weight = 10f
            });
        }

        if (_freezingActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Freezing,
                OriginXZ = world.Player.PosXZ,
                StartSec = nowSec,
                EndSec = _freezingEndSec,
                TargetPartyMask = PartyBitMask.All8
            });
        }
    }
}

/// <summary>
/// DMU P4 凯夫卡 + 新艾克斯迪司 + 混沌（Grand Cross 真伪辩论）组件：
/// 从跨阶段黑板读取真伪状态，按真假翻转分叉雷/压缩水/石化凝视（CursedShriek）规则，并处理白黑反光矩形与加速度炸弹（AccelerationBomb）。
/// </summary>
internal sealed class DmuP4GrandCrossComponent : EncounterComponent
{
    private PartyBitMask _forkedLightningMask;
    private PartyBitMask _compressedWaterMask;
    private float _debuffResolveSec;

    private bool _accelBombActive;
    private float _accelBombEndSec;

    private bool _shriekActive;
    private Vector2 _shriekOriginXZ;
    private float _shriekEndSec;

    /// <summary>构造 DMU P4 Grand Cross 组件。</summary>
    public DmuP4GrandCrossComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _forkedLightningMask = PartyBitMask.Empty;
        _compressedWaterMask = PartyBitMask.Empty;
        _debuffResolveSec = 0f;
        _accelBombActive = false;
        _shriekActive = false;
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
        var endSec = nowSec + MathF.Max(2f, status.RemainingSec);

        switch (status.StatusId)
        {
            case (uint)DMUModule.Sid.ForkedLightning:
                if ((uint)slot < 8u)
                    _forkedLightningMask = _forkedLightningMask.With(slot);
                _debuffResolveSec = endSec;
                break;

            case (uint)DMUModule.Sid.CompressedWater:
                if ((uint)slot < 8u)
                    _compressedWaterMask = _compressedWaterMask.With(slot);
                _debuffResolveSec = endSec;
                break;

            case (uint)DMUModule.Sid.AccelerationBomb:
                if (actor.IsPlayer)
                {
                    _accelBombActive = true;
                    _accelBombEndSec = endSec;
                }
                break;

            case (uint)DMUModule.Sid.CursedShriek:
                _shriekActive = true;
                _shriekOriginXZ = actor.PosXZ;
                _shriekEndSec = endSec;
                break;
        }
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
        switch (status.StatusId)
        {
            case (uint)DMUModule.Sid.ForkedLightning when (uint)slot < 8u:
                _forkedLightningMask = _forkedLightningMask.Without(slot);
                break;
            case (uint)DMUModule.Sid.CompressedWater when (uint)slot < 8u:
                _compressedWaterMask = _compressedWaterMask.Without(slot);
                break;
            case (uint)DMUModule.Sid.AccelerationBomb when actor.IsPlayer:
                _accelBombActive = false;
                break;
            case (uint)DMUModule.Sid.CursedShriek:
                _shriekActive = false;
                break;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;
        var truthBits = Blackboard.GetInt64(DmuCrossPhaseTracker.KeyP4NeoTruthBits);
        var truthCount = (int)Blackboard.GetInt64(DmuCrossPhaseTracker.KeyP4NeoTruthCount);
        var latestBit = truthCount > 0 ? ((truthBits >> ((truthCount - 1) & 31)) & 1L) : 1L;
        var tellingTruth = latestBit != 0L;

        if (!_forkedLightningMask.IsEmpty)
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = (uint)DMUModule.Sid.ForkedLightning,
                StatusId = (uint)DMUModule.Sid.ForkedLightning,
                AffectedPartyMask = _forkedLightningMask,
                RadiusYalms = 8f,
                ResolveAtSec = _debuffResolveSec > nowSec ? _debuffResolveSec : nowSec + 5f,
                RequiresSpread = tellingTruth,
                RequiresStack = !tellingTruth
            });
        }

        if (!_compressedWaterMask.IsEmpty)
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = (uint)DMUModule.Sid.CompressedWater,
                StatusId = (uint)DMUModule.Sid.CompressedWater,
                AffectedPartyMask = _compressedWaterMask,
                RadiusYalms = 8f,
                ResolveAtSec = _debuffResolveSec > nowSec ? _debuffResolveSec : nowSec + 5f,
                RequiresStack = tellingTruth,
                RequiresSpread = !tellingTruth
            });
        }

        if (_accelBombActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Acceleration,
                OriginXZ = world.Player.PosXZ,
                StartSec = nowSec,
                EndSec = _accelBombEndSec,
                TargetPartyMask = world.PlayerSlot >= 0 ? PartyBitMask.FromSlot(world.PlayerSlot) : PartyBitMask.All8
            });
        }

        if (_shriekActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Gaze,
                OriginXZ = _shriekOriginXZ,
                StartSec = nowSec,
                EndSec = _shriekEndSec,
                ExtraParam = tellingTruth ? 0 : 1,
                TargetPartyMask = PartyBitMask.All8
            });
        }
    }
}

/// <summary>
/// DMU P5 神凯夫卡（KefkaP5 终局）综合组件：
/// 覆盖 FellForces 职能分摊、ChaoticFlood 旋转直线、Celestriad 3 轮元素塔 + 钢铁/月环、StrayApocalypse 7 步高速地火（<see cref="SdkTrailingWaveSpec"/>）与 Forsaken 陨石池。
/// </summary>
internal sealed class DmuP5FinalComponent : EncounterComponent
{
    private const int MaxExaLines = 8;
    private static readonly Vector2 ArenaCenter = new(100f, 100f);

    private struct ExaLine
    {
        public Vector2 OriginXZ;
        public Vector2 DirXZ;
        public float NextHitSec;
        public int StepsLeft;
        public float LastConfirmedSec;
    }

    private readonly ExaLine[] _exaLines = new ExaLine[MaxExaLines];
    private readonly Vector2[] _elemTowers = new Vector2[4];
    private readonly byte[] _elemTowerKind = new byte[4]; // 1=Ice, 2=Fire, 3=Thunder
    private int _exaCount;
    private int _elemTowerCount;
    private float _elemTowerEndSec;
    private bool _quakeOutActive;
    private bool _tornadoInActive;
    private Vector2 _choiceOriginXZ;
    private float _choiceEndSec;

    /// <summary>构造 DMU P5 终局组件。</summary>
    public DmuP5FinalComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>当前活跃地火列数。</summary>
    public int ActiveExaLineCount => _exaCount;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_exaLines, 0, _exaLines.Length);
        Array.Clear(_elemTowers, 0, _elemTowers.Length);
        Array.Clear(_elemTowerKind, 0, _elemTowerKind.Length);
        _exaCount = 0;
        _elemTowerCount = 0;
        _quakeOutActive = false;
        _tornadoInActive = false;
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        byte kind = actor.DataId switch
        {
            (uint)DMUModule.Oid.IceTower => 1,
            (uint)DMUModule.Oid.FireTower => 2,
            (uint)DMUModule.Oid.ThunderTower => 3,
            _ => 0
        };
        if (kind != 0 && _elemTowerCount < _elemTowers.Length)
        {
            _elemTowers[_elemTowerCount] = actor.PosXZ;
            _elemTowerKind[_elemTowerCount] = kind;
            _elemTowerCount++;
            _elemTowerEndSec = nowSec + 9f;
        }
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        var endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f;
        switch (cast.ActionId)
        {
            case (uint)DMUModule.Aid.StrayApocalypseExaFlareCast:
                if (_exaCount < MaxExaLines)
                {
                    _exaLines[_exaCount++] = new ExaLine
                    {
                        OriginXZ = caster.PosXZ,
                        DirXZ = SdkMath.DirectionFromFacing(cast.RotationRad),
                        NextHitSec = endSec,
                        StepsLeft = 7,
                        LastConfirmedSec = 0f
                    };
                }
                break;

            case (uint)DMUModule.Aid.CatastrophicChoiceQuake:
                _quakeOutActive = true;
                _tornadoInActive = false;
                _choiceOriginXZ = caster.PosXZ;
                _choiceEndSec = endSec;
                break;

            case (uint)DMUModule.Aid.CatastrophicChoiceTornado:
                _tornadoInActive = true;
                _quakeOutActive = false;
                _choiceOriginXZ = caster.PosXZ;
                _choiceEndSec = endSec;
                break;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)DMUModule.Aid.StrayApocalypseExaFlareCast or (uint)DMUModule.Aid.StrayApocalypseExaFlare)
        {
            for (var i = _exaCount - 1; i >= 0; i--)
            {
                if (Vector2.DistanceSquared(_exaLines[i].OriginXZ, caster.PosXZ) <= 4f)
                {
                    _exaLines[i].OriginXZ += _exaLines[i].DirXZ * 7.071f;
                    _exaLines[i].NextHitSec = nowSec + 0.5f;
                    _exaLines[i].LastConfirmedSec = nowSec;
                    _exaLines[i].StepsLeft--;
                    if (_exaLines[i].StepsLeft <= 0)
                        RemoveExaAt(i);
                    break;
                }
            }
        }
        else if (cast.ActionId is (uint)DMUModule.Aid.Quake or (uint)DMUModule.Aid.Tornado)
        {
            _quakeOutActive = false;
            _tornadoInActive = false;
        }
        else if (cast.ActionId is (uint)DMUModule.Aid.P4FireIII or (uint)DMUModule.Aid.P4BlizzardIII or (uint)DMUModule.Aid.P4ThunderIII)
        {
            _elemTowerCount = 0;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        var nowSec = world.NowSec;
        for (var i = _exaCount - 1; i >= 0; i--)
        {
            if (nowSec > _exaLines[i].NextHitSec + 0.25f)
            {
                _exaLines[i].OriginXZ += _exaLines[i].DirXZ * 7.071f;
                _exaLines[i].NextHitSec += 0.5f;
                _exaLines[i].StepsLeft--;
                if (_exaLines[i].StepsLeft <= 0)
                    RemoveExaAt(i);
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;

        // 1. StrayApocalypse 7 步高速地火（Exaflare + TrailingWaveSpec + 应急疾跑窗口）。
        for (var i = 0; i < _exaCount; i++)
        {
            ref readonly var line = ref _exaLines[i];
            var show = Math.Min(line.StepsLeft, 3);
            for (var s = 0; s < show; s++)
            {
                var pos = line.OriginXZ + (line.DirXZ * (7.071f * s));
                var hitSec = line.NextHitSec + (0.5f * s);
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    pos,
                    6f,
                    MathF.Max(nowSec, hitSec - 0.5f),
                    hitSec,
                    id: (uint)(0xBB3C00 + (i * 8) + s),
                    dangerWeight: 4f,
                    isTrailingWave: true,
                    actionEffectConfirmedAtSec: s == 0 ? line.LastConfirmedSec : 0f));
            }

            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = (uint)(0xBB3C00 + i),
                OriginXZ = line.OriginXZ,
                DirectionXZ = line.DirXZ,
                RadiusYalms = 6f,
                StepDistanceYalms = 7.071f,
                IntervalSec = 0.5f,
                FirstHitAtSec = line.NextHitSec,
                RemainingSteps = line.StepsLeft,
                ActionEffectConfirmedAtSec = line.LastConfirmedSec
            });
        }

        if (_exaCount > 0)
        {
            sink.SubmitSprintWindow(new SdkSprintWindowSpec
            {
                WindowId = (uint)DMUModule.Aid.StrayApocalypseCast,
                Priority = SdkSprintPriority.ContingencySafety,
                StartSec = nowSec,
                EndSec = nowSec + 10f,
                MinDistanceYalms = 16f,
                ReasonCode = "dmu_p5_stray_apocalypse"
            });
        }

        // 2. Celestriad 3 轮元素塔分配（DynamicStackRank）。
        if (_elemTowerCount > 0)
        {
            var slots = default(SdkSlotBuffer8);
            var count = Math.Min(_elemTowerCount, 4);
            for (var i = 0; i < count; i++)
            {
                slots[i] = new SdkSlotCandidate
                {
                    SlotIndex = (byte)i,
                    AnchorXZ = _elemTowers[i],
                    CoreRadiusYalms = 3f,
                    PairGroupId = _elemTowerKind[i],
                    AllowedPositions = PartyPositionMask.All,
                    IsVitalSlot = true
                };
            }

            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = (uint)DMUModule.Aid.Celestriad,
                StageIndex = 0,
                Mode = SdkSlotAssignmentMode.DynamicStackRank,
                SlotCount = (byte)count,
                Slots = slots,
                ResolveAtSec = _elemTowerEndSec > nowSec ? _elemTowerEndSec : nowSec + 5f,
                AllowedPartyMask = PartyBitMask.All8
            });
        }

        // 3. Catastrophic Choice 钢铁 / 月环（以快照窗口 [endSec-0.5, endSec] 提交，保证 SIPP 多波求解可从圈内起步行走撤离）。
        if (_quakeOutActive && _choiceEndSec > nowSec)
        {
            var snapStart = MathF.Max(nowSec, _choiceEndSec - 0.5f);
            sink.SubmitHazard(SdkHazardSpec.Circle(_choiceOriginXZ, 10f, snapStart, _choiceEndSec, id: (uint)DMUModule.Aid.Quake, dangerWeight: 4f));
        }
        else if (_tornadoInActive && _choiceEndSec > nowSec)
        {
            var snapStart = MathF.Max(nowSec, _choiceEndSec - 0.5f);
            sink.SubmitHazard(SdkHazardSpec.Donut(_choiceOriginXZ, 10f, 40f, snapStart, _choiceEndSec, id: (uint)DMUModule.Aid.Tornado, dangerWeight: 4f));
        }
    }

    private void RemoveExaAt(int index)
    {
        var rem = _exaCount - index - 1;
        if (rem > 0)
            Array.Copy(_exaLines, index + 1, _exaLines, index, rem);
        _exaLines[--_exaCount] = default;
    }
}
