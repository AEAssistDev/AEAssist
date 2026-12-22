using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// FRU 跨阶段北侧友方水晶持久追踪器（<see cref="KeepOnPhaseChange"/> = <c>true</c>）：
/// 追踪 P2.5/P4 友方北侧水晶（<see cref="FRUModule.Oid.FragmentOfFate"/> / <see cref="FRUModule.Oid.CrystalOfLight"/>），
/// 跨阶段持久写入 <see cref="EncounterBlackboard"/> 空间注册表并向 2D 战术雷达暴露 <c>"CRYSTAL"</c> 地标。
/// </summary>
internal sealed class FruNorthCrystalTracker : EncounterComponent
{
    /// <summary>黑板空间地标标签。</summary>
    public const string CrystalTag = "north_crystal";

    /// <summary>2D 雷达显示地标名称。</summary>
    public const string CrystalRadarLabel = "CRYSTAL";

    /// <summary>黑板键：北侧水晶最新世界 XZ 坐标。</summary>
    public static readonly ulong KeyCrystalPos = SdkMath.Fnv1a64("fru_north_crystal_pos");

    /// <summary>黑板键：北侧水晶实体 ID。</summary>
    public static readonly ulong KeyCrystalEntity = SdkMath.Fnv1a64("fru_north_crystal_entity");

    /// <summary>黑板键：转阶段次数计数。</summary>
    public static readonly ulong KeyCrystalPhaseChanges = SdkMath.Fnv1a64("fru_north_crystal_phase_changes");

    private static readonly Vector2 ArenaCenter = new(100f, 100f);

    private ulong _crystalEntityId;
    private Vector2 _crystalPosXZ;
    private bool _hasCrystal;
    private int _phaseChangeCount;

    /// <summary>构造 FRU 跨阶段北侧水晶追踪器。</summary>
    public FruNorthCrystalTracker(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>跨阶段永久保留，不因转阶段卸载。</summary>
    public override bool KeepOnPhaseChange => true;

    /// <summary>是否已捕获到北侧友方水晶。</summary>
    public bool HasCrystal => _hasCrystal;

    /// <summary>累计跨阶段次数。</summary>
    public int PhaseChangeCount => _phaseChangeCount;

    /// <inheritdoc />
    public override void Reset()
    {
        _crystalEntityId = 0UL;
        _crystalPosXZ = Vector2.Zero;
        _hasCrystal = false;
        _phaseChangeCount = 0;
    }

    /// <inheritdoc />
    public override void OnPhaseChanged(string oldPhaseId, string newPhaseId)
    {
        _phaseChangeCount++;
        Blackboard.SetInt64(KeyCrystalPhaseChanges, _phaseChangeCount);
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        TryCaptureCrystal(in actor, Module.CurrentPhaseId, nowSec);
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = 0; i < world.Actors.Length; i++)
        {
            var actor = world.Actors[i];
            if (actor.DataId == (uint)FRUModule.Oid.FragmentOfFate
                || (actor.DataId == (uint)FRUModule.Oid.CrystalOfLight && actor.PosXZ.Y <= ArenaCenter.Y))
            {
                TryCaptureCrystal(in actor, world.PhaseId, world.NowSec);
            }
        }
    }

    private void TryCaptureCrystal(in EncounterActor actor, string phaseId, float nowSec)
    {
        if (actor.DataId != (uint)FRUModule.Oid.FragmentOfFate
            && actor.DataId != (uint)FRUModule.Oid.CrystalOfLight)
        {
            return;
        }

        // 优先锁定 FragmentOfFate，其次锁定位于场地北半侧（Z <= 中心 Z）的水晶。
        if (actor.DataId == (uint)FRUModule.Oid.CrystalOfLight && actor.PosXZ.Y > ArenaCenter.Y && _hasCrystal)
            return;

        _crystalEntityId = actor.EntityId;
        _crystalPosXZ = actor.PosXZ;
        _hasCrystal = true;

        Blackboard.UpsertSpatialByEntity(
            CrystalTag,
            actor.EntityId,
            actor.DataId,
            actor.PosXZ,
            actor.FacingRad,
            phaseId,
            nowSec,
            flags: 1u,
            exposeToRadar: true,
            radarLabel: CrystalRadarLabel);
        Blackboard.SetVector2(KeyCrystalPos, actor.PosXZ);
        Blackboard.SetEntityId(KeyCrystalEntity, actor.EntityId);
    }
}

/// <summary>
/// FRU P3 时间压缩·绝（Ultimate Relativity）组件：
/// 1) 短/中/长火、冰环、水/暗分摊与暗核爆发多波次展开（<see cref="SdkDebuffWaveSpec"/>）；
/// 2) <see cref="FRUModule.Sid.Return"/> 回返时空锚点等式（<see cref="SdkTemporalAnchorSpec"/>）与定身前 <see cref="FRUModule.Sid.SpellInWaitingShadoweye"/> 凝视背对锁向；
/// 3) 沙漏加速/减速连线相对北向与激光矩形投影。
/// </summary>
internal sealed class FruP3UltimateRelativityComponent : EncounterComponent
{
    private static readonly Vector2 ArenaCenter = new(100f, 100f);
    private static readonly ulong KeyReturnAnchor = SdkMath.Fnv1a64("fru_p3_return_anchor");

    private readonly byte[] _fireOrder = new byte[8]; // 1=Short (<15s), 2=Mid (<25s), 3=Long (>=25s)
    private readonly float[] _fireExpireSec = new float[8];
    private PartyBitMask _blizzardMask;
    private PartyBitMask _waterMask;
    private PartyBitMask _eruptionMask;
    private PartyBitMask _shadoweyeMask;

    private bool _hasReturnAnchor;
    private Vector2 _returnAnchorXZ;
    private float _returnResolveSec;
    private float _freezeBeforeSec;
    private bool _returnPending;
    private Vector2 _relNorthSum;
    private int _quickenCount;

    /// <summary>构造 FRU P3 时间压缩·绝组件。</summary>
    public FruP3UltimateRelativityComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>是否已锁定玩家回返锚点。</summary>
    public bool HasRecordedReturnAnchor => _hasReturnAnchor;

    /// <summary>已记录的回返锚点坐标。</summary>
    public Vector2 RecordedReturnAnchorXZ => _returnAnchorXZ;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_fireOrder, 0, _fireOrder.Length);
        Array.Clear(_fireExpireSec, 0, _fireExpireSec.Length);
        _blizzardMask = PartyBitMask.Empty;
        _waterMask = PartyBitMask.Empty;
        _eruptionMask = PartyBitMask.Empty;
        _shadoweyeMask = PartyBitMask.Empty;
        _hasReturnAnchor = false;
        _returnAnchorXZ = ArenaCenter;
        _returnResolveSec = 0f;
        _freezeBeforeSec = 0f;
        _returnPending = false;
        _relNorthSum = Vector2.Zero;
        _quickenCount = 0;
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (source.DataId == (uint)FRUModule.Oid.DelightsHourglass
            && tether.TetherId == (uint)FRUModule.TetherId.UltimateRelativityQuicken)
        {
            _relNorthSum += source.PosXZ - ArenaCenter;
            _quickenCount++;
        }
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
        if ((uint)slot >= 8u)
            return;

        var rem = status.RemainingSec > 0f ? status.RemainingSec : 12f;
        switch (status.StatusId)
        {
            case (uint)FRUModule.Sid.SpellInWaitingDarkFire:
                _fireOrder[slot] = rem < 15f ? (byte)1 : (rem < 25f ? (byte)2 : (byte)3);
                _fireExpireSec[slot] = nowSec + rem;
                break;

            case (uint)FRUModule.Sid.SpellInWaitingDarkBlizzard:
                _blizzardMask = _blizzardMask.With(slot);
                break;

            case (uint)FRUModule.Sid.SpellInWaitingDarkWater:
            case (uint)FRUModule.Sid.SpellInWaitingUnholyDarkness:
                _waterMask = _waterMask.With(slot);
                break;

            case (uint)FRUModule.Sid.SpellInWaitingDarkEruption:
                _eruptionMask = _eruptionMask.With(slot);
                break;

            case (uint)FRUModule.Sid.SpellInWaitingShadoweye:
                _shadoweyeMask = _shadoweyeMask.With(slot);
                break;

            case (uint)FRUModule.Sid.SpellInWaitingReturn:
                if (actor.IsPlayer)
                {
                    _returnPending = true;
                    _returnResolveSec = nowSec + rem;
                    _freezeBeforeSec = MathF.Max(nowSec + 0.5f, _returnResolveSec - 1.5f);
                }
                break;

            case (uint)FRUModule.Sid.Return:
                if (actor.IsPlayer)
                {
                    _hasReturnAnchor = true;
                    _returnPending = true;
                    _returnAnchorXZ = actor.PosXZ;
                    _returnResolveSec = nowSec + MathF.Max(2f, rem);
                    _freezeBeforeSec = MathF.Max(nowSec + 0.4f, _returnResolveSec - 1.2f);
                    Blackboard.SetVector2(KeyReturnAnchor, actor.PosXZ);
                }
                break;
        }
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (actor.IsPlayer && status.StatusId == (uint)FRUModule.Sid.Return)
            _returnPending = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;
        var center = world.Arena.Shape != SdkArenaShape.Unbounded ? world.Arena.CenterXZ : ArenaCenter;

        // 1. 短/中/长火多波 DebuffWaveExpander 展开。
        for (byte tier = 1; tier <= 3; tier++)
        {
            var tierMask = PartyBitMask.Empty;
            var earliestSec = float.MaxValue;
            for (var s = 0; s < 8; s++)
            {
                if (_fireOrder[s] != tier)
                    continue;
                tierMask = tierMask.With(s);
                if (_fireExpireSec[s] < earliestSec)
                    earliestSec = _fireExpireSec[s];
            }

            if (!tierMask.IsEmpty && earliestSec >= nowSec - 0.1f)
            {
                sink.SubmitDebuffWave(new SdkDebuffWaveSpec
                {
                    WaveId = (uint)(0x9D5400 + tier),
                    StatusId = (uint)FRUModule.Sid.SpellInWaitingDarkFire,
                    AffectedPartyMask = tierMask,
                    RadiusYalms = 8f,
                    ResolveAtSec = earliestSec,
                    RequiresSpread = true
                });
            }
        }

        // 2. 冰月环与暗水分摊波次。
        if (!_blizzardMask.IsEmpty)
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = (uint)FRUModule.Sid.SpellInWaitingDarkBlizzard,
                StatusId = (uint)FRUModule.Sid.SpellInWaitingDarkBlizzard,
                AffectedPartyMask = _blizzardMask,
                TargetXZ = center,
                RadiusYalms = 12f,
                ResolveAtSec = nowSec + 8f,
                RequiresStack = true
            });
        }

        if (!_waterMask.IsEmpty)
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = (uint)FRUModule.Sid.SpellInWaitingDarkWater,
                StatusId = (uint)FRUModule.Sid.SpellInWaitingDarkWater,
                AffectedPartyMask = _waterMask,
                TargetXZ = center,
                RadiusYalms = 6f,
                ResolveAtSec = nowSec + 8f,
                RequiresStack = true
            });
        }

        // 3. Return 回返时空锚点与定身前 Shadoweye 凝视背对锁向（TemporalAnchorConstraint + Gaze）。
        if (_returnPending || _hasReturnAnchor || !_shadoweyeMask.IsEmpty)
        {
            var relNorth = _quickenCount > 0
                ? SdkMath.NormalizeOrDefault(_relNorthSum, new Vector2(0f, -1f))
                : new Vector2(0f, -1f);
            var anchorXZ = _hasReturnAnchor
                ? _returnAnchorXZ
                : center + (relNorth * 9.5f);

            // 背对场中 Shadoweye：目标朝向为从场中心指向锚点外侧。
            var outwardFacing = SdkMath.FacingBetween(center, anchorXZ);
            var returnAt = _returnResolveSec > nowSec ? _returnResolveSec : nowSec + 5f;
            var freezeAt = _freezeBeforeSec > nowSec ? _freezeBeforeSec : MathF.Max(nowSec + 0.5f, returnAt - 1.2f);

            sink.SubmitTemporalAnchor(new SdkTemporalAnchorSpec
            {
                RuleId = (uint)FRUModule.Sid.Return,
                AnchorXZ = anchorXZ,
                LockFacingRad = outwardFacing,
                HasFacingLock = true,
                ReturnAtSec = returnAt,
                FreezeBeforeSec = freezeAt,
                AnchorRadiusYalms = 0.6f
            });

            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Gaze,
                OriginXZ = center,
                StartSec = nowSec,
                EndSec = returnAt,
                TargetPartyMask = PartyBitMask.All8
            });
        }
    }
}

/// <summary>
/// FRU P3 启示录（Apocalypse）组件：
/// 追踪中心向双侧旋转扩爆的 9y 光球行进波（<see cref="SdkTrailingWaveSpec"/>，ActionEffect 实测解封）与位移疾跑窗口，兼顾黑暗之舞击退。
/// </summary>
internal sealed class FruP3ApocalypseComponent : EncounterComponent
{
    private static readonly Vector2 ArenaCenter = new(100f, 100f);

    private bool _active;
    private float _startAngleRad;
    private float _stepAngleRad = MathF.PI / 6f;
    private float _firstHitSec;
    private int _remainingWaves;
    private float _lastConfirmedSec;
    private bool _darkestDanceKbActive;
    private Vector2 _darkestDanceOriginXZ;
    private float _darkestDanceEndSec;

    /// <summary>构造 FRU P3 启示录组件。</summary>
    public FruP3ApocalypseComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>已结算启示录波次数。</summary>
    public int NumExplosions { get; private set; }

    /// <inheritdoc />
    public override void Reset()
    {
        _active = false;
        _startAngleRad = 0f;
        _stepAngleRad = MathF.PI / 6f;
        _firstHitSec = 0f;
        _remainingWaves = 0;
        _lastConfirmedSec = 0f;
        _darkestDanceKbActive = false;
        NumExplosions = 0;
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId != (uint)FRUModule.Oid.ApocalypseLight)
            return;

        _active = true;
        if (Vector2.DistanceSquared(actor.PosXZ, ArenaCenter) <= 1f)
            _startAngleRad = actor.FacingRad;
        else
        {
            var toLight = SdkMath.FacingBetween(ArenaCenter, actor.PosXZ);
            var diff = SdkMath.NormalizeSignedAngle(actor.FacingRad - toLight);
            _stepAngleRad = diff >= 0f ? MathF.PI / 6f : -MathF.PI / 6f;
        }
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)FRUModule.Aid.Apocalypse)
        {
            _active = true;
            _firstHitSec = nowSec + 10f;
            _remainingWaves = 6;
        }
        else if (cast.ActionId == (uint)FRUModule.Aid.DarkestDance)
        {
            _darkestDanceKbActive = true;
            _darkestDanceOriginXZ = caster.PosXZ;
            _darkestDanceEndSec = nowSec + 7.5f;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)FRUModule.Aid.ApocalypseAOE)
        {
            NumExplosions++;
            _lastConfirmedSec = nowSec;
            if (_remainingWaves > 0)
                _remainingWaves--;
            _firstHitSec = nowSec + 2f;
            if (_remainingWaves <= 0)
                _active = false;
        }
        else if (cast.ActionId == (uint)FRUModule.Aid.DarkestDanceKnockback)
        {
            _darkestDanceKbActive = false;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;
        var center = world.Arena.Shape != SdkArenaShape.Unbounded ? world.Arena.CenterXZ : ArenaCenter;

        if (_active && _remainingWaves > 0)
        {
            var waveStep = 6 - _remainingWaves;
            var angle = SdkMath.NormalizeSignedAngle(_startAngleRad + (_stepAngleRad * waveStep));
            var dir = SdkMath.DirectionFromFacing(angle);
            var hitSec = _firstHitSec > nowSec ? _firstHitSec : nowSec + 2f;

            var posA = center + (dir * 14f);
            var posB = center - (dir * 14f);
            sink.SubmitHazard(SdkHazardSpec.Circle(posA, 9f, nowSec, hitSec, id: 0x9D6901u, dangerWeight: 4f, isTrailingWave: true, actionEffectConfirmedAtSec: _lastConfirmedSec));
            sink.SubmitHazard(SdkHazardSpec.Circle(posB, 9f, nowSec, hitSec, id: 0x9D6902u, dangerWeight: 4f, isTrailingWave: true, actionEffectConfirmedAtSec: _lastConfirmedSec));

            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = (uint)FRUModule.Aid.ApocalypseAOE,
                OriginXZ = posA,
                DirectionXZ = new Vector2(-dir.Y, dir.X) * MathF.Sign(_stepAngleRad),
                RadiusYalms = 9f,
                StepDistanceYalms = 7f,
                IntervalSec = 2f,
                FirstHitAtSec = hitSec,
                RemainingSteps = _remainingWaves,
                ActionEffectConfirmedAtSec = _lastConfirmedSec
            });

            sink.SubmitSprintWindow(new SdkSprintWindowSpec
            {
                WindowId = (uint)FRUModule.Aid.Apocalypse,
                Priority = SdkSprintPriority.ContingencySafety,
                StartSec = nowSec,
                EndSec = hitSec + 4f,
                MinDistanceYalms = 14f,
                ReasonCode = "fru_p3_apocalypse_dodge"
            });

            // 启示录安全象限 8 人换位槽位（p3.apoc_swap: SupportSwap vs DpsSwap + SlotUptimeAffinity）。
            var isDpsSwap = Module.ActiveStrategy.IsOption(FRUModule.OptP3ApocSwap, "DpsSwap");
            var safeDir = new Vector2(-dir.Y, dir.X);
            var apocSlots = default(SdkSlotBuffer8);
            var selfPos = world.GetPartyPosition(world.PlayerSlot);
            if (selfPos == PartyPosition.None)
                selfPos = world.Player.PartyPosition;

            for (var i = 0; i < 8; i++)
            {
                var posEnum = (PartyPosition)(i + 1);
                var isDps = posEnum is PartyPosition.D1 or PartyPosition.D2 or PartyPosition.D3 or PartyPosition.D4;
                var side = (i & 1) == 0 ? 1f : -1f;
                if ((isDpsSwap && isDps) || (!isDpsSwap && !isDps))
                    side = -side;

                var radius = posEnum is PartyPosition.MT or PartyPosition.ST or PartyPosition.D1 or PartyPosition.D2
                    ? 6.5f
                    : (posEnum == PartyPosition.D3 ? 13.5f : 10.5f);
                var laneOffset = (isDps ? -1.8f : 1.8f) * dir;
                var anchor = center + (safeDir * (side * radius)) + laneOffset;
                var affinity = posEnum is PartyPosition.MT or PartyPosition.ST or PartyPosition.D1 or PartyPosition.D2
                    ? SlotUptimeAffinity.MeleeMaxUptime
                    : (posEnum == PartyPosition.D3 ? SlotUptimeAffinity.OuterBait : SlotUptimeAffinity.CasterLowMove);

                apocSlots[i] = new SdkSlotCandidate
                {
                    SlotIndex = (byte)i,
                    AnchorXZ = anchor,
                    CoreRadiusYalms = 1.6f,
                    PairGroupId = (byte)(side > 0f ? 1 : 2),
                    PreferredPosition = posEnum,
                    AllowedPositions = PartyPositionMask.All,
                    IsVitalSlot = true,
                    UptimeAffinity = affinity
                };
            }

            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = (uint)FRUModule.Aid.Apocalypse,
                StageIndex = (byte)waveStep,
                Mode = SdkSlotAssignmentMode.RoleBalancedPairStack,
                SlotCount = 8,
                Slots = apocSlots,
                ResolveAtSec = hitSec,
                AllowedPartyMask = PartyBitMask.All8
            });
        }

        if (_darkestDanceKbActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Knockback,
                OriginXZ = _darkestDanceOriginXZ,
                DistanceYalms = 21f,
                StartSec = nowSec,
                EndSec = _darkestDanceEndSec,
                IsRadial = true,
                ImmuneCanNegate = true,
                TargetPartyMask = PartyBitMask.All8
            });
        }
    }
}

/// <summary>
/// FRU P4 结晶时间（Crystallize Time — 跨阶段水晶保护标杆）组件：
/// 1) 从 <see cref="EncounterBlackboard"/> 读取 <see cref="FruNorthCrystalTracker"/> 追踪的北侧友方水晶，提交 <see cref="SdkCoupledBandKind.AllyCrystalMinkowski"/> 膨胀禁区；
/// 2) 提交 <see cref="SdkSprintPriority.MandatoryHard"/> 强制疾跑窗口；
/// 3) 追踪冰/风击退/龙头/沙漏与二次回返 <see cref="SdkTemporalAnchorSpec"/>。
/// </summary>
internal sealed class FruP4CrystallizeTimeComponent : EncounterComponent
{
    private const float CrystalProtectedRadiusYalms = 3.5f;
    private const float PlayerAoeMinkowskiRadiusYalms = 12f;

    private static readonly Vector2 ArenaCenter = new(100f, 100f);
    private static readonly Vector2 DefaultNorthCrystalXZ = new(100f, 84f);

    private struct HourglassAoe
    {
        public Vector2 OriginXZ;
        public float EndSec;
    }

    private readonly HourglassAoe[] _hourglasses = new HourglassAoe[8];
    private int _hourglassCount;

    private bool _active;
    private float _startSec;
    private bool _aeroKnockbackActive;
    private Vector2 _aeroOriginXZ;
    private float _aeroEndSec;
    private bool _secondReturnActive;
    private Vector2 _secondReturnAnchorXZ;
    private float _secondReturnAtSec;
    private float _tidalLastConfirmedSec;
    private bool _tidalActive;
    private Vector2 _tidalOriginXZ;
    private Vector2 _tidalDirXZ = new(0f, 1f);
    private float _tidalFirstHitSec;
    private int _tidalStepsLeft;

    /// <summary>构造 FRU P4 结晶时间组件。</summary>
    public FruP4CrystallizeTimeComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>是否处于结晶时间活跃窗口。</summary>
    public bool IsMechanicActive => _active;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_hourglasses, 0, _hourglasses.Length);
        _hourglassCount = 0;
        _active = false;
        _startSec = 0f;
        _aeroKnockbackActive = false;
        _secondReturnActive = false;
        _secondReturnAnchorXZ = ArenaCenter + new Vector2(0f, 10f);
        _secondReturnAtSec = 0f;
        _tidalLastConfirmedSec = 0f;
        _tidalActive = false;
        _tidalStepsLeft = 0;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        var endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 6f;
        switch (cast.ActionId)
        {
            case (uint)FRUModule.Aid.CrystallizeTimeUsurper:
            case (uint)FRUModule.Aid.CrystallizeTimeOracle:
                _active = true;
                _startSec = nowSec;
                break;

            case (uint)FRUModule.Aid.CrystallizeTimeMaelstrom:
                _active = true;
                if (_hourglassCount < _hourglasses.Length)
                {
                    _hourglasses[_hourglassCount++] = new HourglassAoe
                    {
                        OriginXZ = caster.PosXZ,
                        EndSec = endSec
                    };
                }
                break;

            case (uint)FRUModule.Aid.TidalLightAOEFirst:
                _active = true;
                _tidalActive = true;
                _tidalOriginXZ = caster.PosXZ;
                _tidalDirXZ = SdkMath.DirectionFromFacing(cast.RotationRad);
                _tidalFirstHitSec = endSec;
                _tidalStepsLeft = 4;
                break;
        }
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        switch (status.StatusId)
        {
            case (uint)FRUModule.Sid.SpellInWaitingDarkAero:
                _active = true;
                _aeroKnockbackActive = true;
                _aeroOriginXZ = actor.PosXZ;
                _aeroEndSec = nowSec + MathF.Max(3f, status.RemainingSec);
                break;

            case (uint)FRUModule.Sid.Return:
            case (uint)FRUModule.Sid.SpellInWaitingReturn:
                if (actor.IsPlayer)
                {
                    _active = true;
                    _secondReturnActive = true;
                    _secondReturnAnchorXZ = actor.PosXZ;
                    _secondReturnAtSec = nowSec + MathF.Max(3f, status.RemainingSec);
                }
                break;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        switch (cast.ActionId)
        {
            case (uint)FRUModule.Aid.CrystallizeTimeDarkAero:
                _aeroKnockbackActive = false;
                break;

            case (uint)FRUModule.Aid.TidalLightAOEFirst:
            case (uint)FRUModule.Aid.TidalLightAOERest:
                _tidalLastConfirmedSec = nowSec;
                _tidalOriginXZ += _tidalDirXZ * 10f;
                _tidalFirstHitSec = nowSec + 2f;
                if (_tidalStepsLeft > 0)
                    _tidalStepsLeft--;
                if (_tidalStepsLeft <= 0)
                    _tidalActive = false;
                break;

            case (uint)FRUModule.Aid.CrystallizeTimeMaelstrom:
                if (_hourglassCount > 0)
                {
                    Array.Copy(_hourglasses, 1, _hourglasses, 0, _hourglassCount - 1);
                    _hourglasses[--_hourglassCount] = default;
                }
                break;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        var nowSec = world.NowSec;
        for (var i = _hourglassCount - 1; i >= 0; i--)
        {
            if (nowSec > _hourglasses[i].EndSec + 0.2f)
            {
                var rem = _hourglassCount - i - 1;
                if (rem > 0)
                    Array.Copy(_hourglasses, i + 1, _hourglasses, i, rem);
                _hourglasses[--_hourglassCount] = default;
            }
        }

        if (_aeroKnockbackActive && nowSec > _aeroEndSec + 0.2f)
            _aeroKnockbackActive = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;
        var center = world.Arena.Shape != SdkArenaShape.Unbounded ? world.Arena.CenterXZ : ArenaCenter;

        // 1. 跨阶段读取北侧友方水晶，施加友方水晶 Minkowski 膨胀禁区（保护水晶不被任何玩家 AoE 击碎！）。
        var crystalEntityId = Blackboard.GetEntityId(FruNorthCrystalTracker.KeyCrystalEntity);
        var crystalPos = Blackboard.TryGetVector2(FruNorthCrystalTracker.KeyCrystalPos, out var recordedPos)
            ? recordedPos
            : DefaultNorthCrystalXZ;

        if (_active || crystalEntityId != 0UL)
        {
            sink.SubmitCoupledBand(new SdkCoupledBandSpec
            {
                RuleId = (uint)FRUModule.Oid.FragmentOfFate,
                Kind = SdkCoupledBandKind.AllyCrystalMinkowski,
                PartnerEntityId = crystalEntityId,
                AnchorXZ = crystalPos,
                MinDistanceYalms = PlayerAoeMinkowskiRadiusYalms,
                MaxDistanceYalms = 0f,
                ExclusionRadiusYalms = CrystalProtectedRadiusYalms,
                StartSec = nowSec,
                EndSec = nowSec + 12f,
                Weight = 16f
            });
        }

        if (!_active)
            return;

        // 2. 结晶时间硬性必交疾跑窗口（MandatoryHard）。
        sink.SubmitSprintWindow(new SdkSprintWindowSpec
        {
            WindowId = (uint)FRUModule.Aid.CrystallizeTimeUsurper,
            Priority = SdkSprintPriority.MandatoryHard,
            StartSec = _startSec > 0f ? _startSec : nowSec,
            EndSec = (_startSec > 0f ? _startSec : nowSec) + 25f,
            MinDistanceYalms = 26f,
            ReasonCode = "fru_p4_crystallize_time_mandatory"
        });

        // 3. 沙漏 12y 爆炸危险区与龙头（DrachenWanderer）动态危险区。
        for (var i = 0; i < _hourglassCount; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(
                _hourglasses[i].OriginXZ,
                12f,
                nowSec,
                _hourglasses[i].EndSec,
                id: (uint)(0x9D6B00 + i),
                dangerWeight: 4f));
        }

        for (var i = 0; i < world.Actors.Length; i++)
        {
            var actor = world.Actors[i];
            if (actor.DataId == (uint)FRUModule.Oid.DrachenWanderer && !actor.IsDead)
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    actor.PosXZ,
                    4.5f,
                    nowSec,
                    nowSec + 2.5f,
                    id: (uint)(0x45AC00 + (i & 0xF)),
                    dangerWeight: 3.5f));
            }
        }

        // 4. 暗风击退（30y 径向）。
        if (_aeroKnockbackActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Knockback,
                OriginXZ = _aeroOriginXZ,
                DistanceYalms = 30f,
                StartSec = nowSec,
                EndSec = _aeroEndSec,
                IsRadial = true,
                ImmuneCanNegate = true,
                TargetPartyMask = PartyBitMask.All8
            });
        }

        // 5. 光波推进（TidalLight 穿尾行进波）。
        if (_tidalActive && _tidalStepsLeft > 0)
        {
            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = (uint)FRUModule.Aid.TidalLightAOEFirst,
                OriginXZ = _tidalOriginXZ,
                DirectionXZ = _tidalDirXZ,
                RadiusYalms = 5f,
                StepDistanceYalms = 10f,
                IntervalSec = 2f,
                FirstHitAtSec = _tidalFirstHitSec,
                RemainingSteps = _tidalStepsLeft,
                ActionEffectConfirmedAtSec = _tidalLastConfirmedSec
            });
        }

        // 6. 结晶时间站位锚点构型（p4.ct_anchor: YShape vs Hourglass，全部远离北侧水晶禁区 >= 16.5y）+ SlotUptimeAffinity。
        var isHourglass = Module.ActiveStrategy.IsOption(FRUModule.OptP4CtAnchor, "Hourglass");
        var ctSlots = default(SdkSlotBuffer8);
        var selfPos = world.GetPartyPosition(world.PlayerSlot);
        if (selfPos == PartyPosition.None)
            selfPos = world.Player.PartyPosition;
        var myCtSlot = -1;
        for (var i = 0; i < 8; i++)
        {
            var posEnum = (PartyPosition)(i + 1);
            Vector2 anchor;
            if (isHourglass)
            {
                // Hourglass 沙漏构型：东西两侧对称展开，近战在东西内缘（距中心 ~11y），远程在南外缘。
                anchor = posEnum switch
                {
                    PartyPosition.MT => center + new Vector2(-9.5f, 6.5f),
                    PartyPosition.ST => center + new Vector2(9.5f, 6.5f),
                    PartyPosition.D1 => center + new Vector2(-7.5f, 9.5f),
                    PartyPosition.D2 => center + new Vector2(7.5f, 9.5f),
                    PartyPosition.H1 => center + new Vector2(-12.5f, 11.5f),
                    PartyPosition.H2 => center + new Vector2(12.5f, 11.5f),
                    PartyPosition.D4 => center + new Vector2(-5.0f, 14.5f),
                    _ => center + new Vector2(5.0f, 16.0f)
                };
            }
            else
            {
                // YShape Y 字构型（CN-Moogle 默认）：近战靠中南贴 Boss（Z=+3.5..+6.5），法系中南稳站，远敏最南外圈引导。
                anchor = posEnum switch
                {
                    PartyPosition.MT => center + new Vector2(-3.5f, 4.0f),
                    PartyPosition.ST => center + new Vector2(3.5f, 4.0f),
                    PartyPosition.D1 => center + new Vector2(-3.0f, 6.0f),
                    PartyPosition.D2 => center + new Vector2(3.0f, 6.0f),
                    PartyPosition.H1 => center + new Vector2(-8.5f, 10.0f),
                    PartyPosition.H2 => center + new Vector2(8.5f, 10.0f),
                    PartyPosition.D4 => center + new Vector2(0.0f, 11.5f),
                    _ => center + new Vector2(0.0f, 16.5f)
                };
            }

            var affinity = posEnum is PartyPosition.MT or PartyPosition.ST or PartyPosition.D1 or PartyPosition.D2
                ? SlotUptimeAffinity.MeleeMaxUptime
                : (posEnum == PartyPosition.D3 ? SlotUptimeAffinity.OuterBait : SlotUptimeAffinity.CasterLowMove);

            ctSlots[i] = new SdkSlotCandidate
            {
                SlotIndex = (byte)i,
                AnchorXZ = anchor,
                CoreRadiusYalms = 1.8f,
                PairGroupId = (byte)(i / 2),
                PreferredPosition = posEnum,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true,
                UptimeAffinity = affinity
            };

            if (selfPos == posEnum)
                myCtSlot = i;
        }

        sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
        {
            RuleId = (uint)FRUModule.Aid.CrystallizeTimeUsurper,
            StageIndex = 0,
            Mode = SdkSlotAssignmentMode.PriorityQueue,
            SlotCount = 8,
            Slots = ctSlots,
            ResolveAtSec = nowSec + 10f,
            AllowedPartyMask = PartyBitMask.All8
        });

        if (myCtSlot >= 0 && !_secondReturnActive)
        {
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.SoakDisk,
                TargetXZ = ctSlots[myCtSlot].AnchorXZ,
                RadiusYalms = 1.8f,
                Weight = 12f,
                StartSec = nowSec,
                EndSec = nowSec + 10f,
                DeadbandYalms = 0.25f,
                IsMandatory = true
            });
        }

        // 7. 结晶时间二次回返锚点（TemporalAnchorConstraint）。
        if (_secondReturnActive)
        {
            var returnAt = _secondReturnAtSec > nowSec ? _secondReturnAtSec : nowSec + 4f;
            sink.SubmitTemporalAnchor(new SdkTemporalAnchorSpec
            {
                RuleId = (uint)FRUModule.Aid.CrystallizeTimeOracle,
                AnchorXZ = _secondReturnAnchorXZ,
                LockFacingRad = SdkMath.FacingBetween(center, _secondReturnAnchorXZ),
                HasFacingLock = true,
                ReturnAtSec = returnAt,
                FreezeBeforeSec = MathF.Max(nowSec + 0.3f, returnAt - 1f),
                AnchorRadiusYalms = 0.75f
            });
        }
    }
}

/// <summary>
/// FRU P5 潘多拉（Pandora）综合组件：
/// 覆盖光尘之剑地火（Fulgent Blade <see cref="SdkTrailingWaveSpec"/>）、失乐园光暗翼与踩塔（Paradise Regained）及星灵对撞双直线分摊（Polarizing Strikes）。
/// </summary>
internal sealed class FruP5PandoraComponent : EncounterComponent
{
    private const int MaxFulgentLines = 8;
    private static readonly Vector2 ArenaCenter = new(100f, 100f);

    private struct FulgentLine
    {
        public Vector2 OriginXZ;
        public Vector2 DirXZ;
        public float FacingRad;
        public float NextHitSec;
        public int StepsLeft;
        public float LastConfirmedSec;
    }

    private readonly FulgentLine[] _lines = new FulgentLine[MaxFulgentLines];
    private readonly Vector2[] _towers = new Vector2[4];
    private int _lineCount;
    private int _towerCount;
    private float _towerResolveSec;
    private bool _wingsDarkFirst;
    private bool _wingsActive;
    private float _wingsEndSec;

    /// <summary>构造 FRU P5 潘多拉组件。</summary>
    public FruP5PandoraComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_lines, 0, _lines.Length);
        Array.Clear(_towers, 0, _towers.Length);
        _lineCount = 0;
        _towerCount = 0;
        _towerResolveSec = 0f;
        _wingsActive = false;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        var endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 7f;
        switch (cast.ActionId)
        {
            case (uint)FRUModule.Aid.PathOfLightFirst:
            case (uint)FRUModule.Aid.PathOfDarknessFirst:
                if (_lineCount < MaxFulgentLines)
                {
                    _lines[_lineCount++] = new FulgentLine
                    {
                        OriginXZ = caster.PosXZ,
                        DirXZ = SdkMath.DirectionFromFacing(cast.RotationRad),
                        FacingRad = cast.RotationRad,
                        NextHitSec = endSec,
                        StepsLeft = 8,
                        LastConfirmedSec = 0f
                    };
                }
                break;

            case (uint)FRUModule.Aid.WingsDarkAndLightDL:
            case (uint)FRUModule.Aid.WingsDarkAndLightLD:
                _wingsActive = true;
                _wingsDarkFirst = cast.ActionId == (uint)FRUModule.Aid.WingsDarkAndLightDL;
                _wingsEndSec = endSec;
                break;
        }
    }

    /// <inheritdoc />
    public override void OnMapEffect(in MapEffectEvent mapEffect)
    {
        if (mapEffect.Index is >= 51 and <= 53 && mapEffect.State == 0x00020001u && _towerCount < _towers.Length)
        {
            var deg = mapEffect.Index switch
            {
                51 => -120f,
                52 => 120f,
                _ => 0f
            };
            var rad = deg * (MathF.PI / 180f);
            _towers[_towerCount++] = ArenaCenter + (SdkMath.DirectionFromFacing(rad) * 7f);
            _towerResolveSec = mapEffect.ObservedAtSec + 9.5f;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)FRUModule.Aid.PathOfLightFirst or (uint)FRUModule.Aid.PathOfLightRest
            or (uint)FRUModule.Aid.PathOfDarknessFirst or (uint)FRUModule.Aid.PathOfDarknessRest)
        {
            for (var i = _lineCount - 1; i >= 0; i--)
            {
                if (Vector2.DistanceSquared(_lines[i].OriginXZ, caster.PosXZ) <= 4f)
                {
                    _lines[i].OriginXZ += _lines[i].DirXZ * 5f;
                    _lines[i].NextHitSec = nowSec + 2f;
                    _lines[i].LastConfirmedSec = nowSec;
                    _lines[i].StepsLeft--;
                    if (_lines[i].StepsLeft <= 0)
                        RemoveLineAt(i);
                    break;
                }
            }
        }
        else if (cast.ActionId == (uint)FRUModule.Aid.WingsDarkAndLightExplosion && _towerCount > 0)
        {
            Array.Copy(_towers, 1, _towers, 0, _towerCount - 1);
            _towers[--_towerCount] = default;
        }
        else if (cast.ActionId is (uint)FRUModule.Aid.WingsDarkAndLightCleaveLight or (uint)FRUModule.Aid.WingsDarkAndLightCleaveDark)
        {
            _wingsActive = false;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        var nowSec = world.NowSec;
        for (var i = _lineCount - 1; i >= 0; i--)
        {
            if (nowSec > _lines[i].NextHitSec + 0.35f)
            {
                _lines[i].OriginXZ += _lines[i].DirXZ * 5f;
                _lines[i].NextHitSec += 2f;
                _lines[i].StepsLeft--;
                if (_lines[i].StepsLeft <= 0)
                    RemoveLineAt(i);
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;

        // 1. 光尘之剑地火（Fulgent Blade Exaflare + TrailingWaveSpec）。
        for (var i = 0; i < _lineCount; i++)
        {
            ref readonly var l = ref _lines[i];
            sink.SubmitHazard(SdkHazardSpec.Rect(
                l.OriginXZ,
                l.FacingRad,
                5f,
                40f,
                MathF.Max(nowSec, l.NextHitSec - 2f),
                l.NextHitSec,
                id: (uint)(0x9D7300 + i),
                dangerWeight: 4f));

            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = (uint)(0x9D7300 + i),
                OriginXZ = l.OriginXZ,
                DirectionXZ = l.DirXZ,
                RadiusYalms = 2.5f,
                StepDistanceYalms = 5f,
                IntervalSec = 2f,
                FirstHitAtSec = l.NextHitSec,
                RemainingSteps = l.StepsLeft,
                ActionEffectConfirmedAtSec = l.LastConfirmedSec
            });
        }

        // 2. 失乐园踩塔（2 人塔）与光暗翼极值连线引导。
        if (_towerCount > 0)
        {
            var roleOrder = Module.ActiveStrategy.RolePriorityOrder;
            var slots = default(SdkSlotBuffer8);
            var count = Math.Min(_towerCount, 3);
            for (var i = 0; i < count; i++)
            {
                var pref = roleOrder[i % roleOrder.Length];
                var aff = pref is PartyPosition.MT or PartyPosition.ST or PartyPosition.D1 or PartyPosition.D2
                    ? SlotUptimeAffinity.MeleeMaxUptime
                    : (pref == PartyPosition.D3 ? SlotUptimeAffinity.OuterBait : SlotUptimeAffinity.CasterLowMove);
                slots[i] = new SdkSlotCandidate
                {
                    SlotIndex = (byte)i,
                    AnchorXZ = _towers[i],
                    CoreRadiusYalms = 3f,
                    PreferredPosition = pref,
                    AllowedPositions = PartyPositionMask.All,
                    IsVitalSlot = true,
                    UptimeAffinity = aff
                };
            }

            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = (uint)FRUModule.Aid.ParadiseRegained,
                StageIndex = 0,
                Mode = SdkSlotAssignmentMode.PriorityQueue,
                SlotCount = (byte)count,
                Slots = slots,
                ResolveAtSec = _towerResolveSec > nowSec ? _towerResolveSec : nowSec + 6f,
                AllowedPartyMask = PartyBitMask.All8
            });
        }

        if (_wingsActive && world.Player.Role == JobRole.Tank)
        {
            sink.SubmitCoupledBand(new SdkCoupledBandSpec
            {
                RuleId = _wingsDarkFirst ? (uint)FRUModule.Aid.WingsDarkAndLightDL : (uint)FRUModule.Aid.WingsDarkAndLightLD,
                Kind = SdkCoupledBandKind.ExtremumBait,
                AnchorXZ = world.HasPrimaryBoss ? world.PrimaryBoss.PosXZ : ArenaCenter,
                MinDistanceYalms = _wingsDarkFirst ? 0f : 14f,
                MaxDistanceYalms = _wingsDarkFirst ? 6f : 0f,
                StartSec = nowSec,
                EndSec = _wingsEndSec,
                Weight = 9f
            });
        }
    }

    private void RemoveLineAt(int index)
    {
        var rem = _lineCount - index - 1;
        if (rem > 0)
            Array.Copy(_lines, index + 1, _lines, index, rem);
        _lines[--_lineCount] = default;
    }
}
