using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// TOP P1 循环程序（Program Loop）组件：
/// 追踪 4 轮 InLine1..4 序号、Tower2 踩塔与 Blaster 连线引导，提交 <see cref="SdkSlotAssignmentSpec"/> 与跨阶段 63s 疾跑预留窗口（防止 Looper 误交疾跑，留给 Pantokrator 连续切边）。
/// </summary>
internal sealed class TopP1ProgramLoopComponent : EncounterComponent
{
    private const float TowerRadius = 3f;
    private const float TetherAoeRadius = 15f;
    private const float PantokratorSprintReserveDelaySec = 63f;

    private static readonly Vector2 ArenaCenter = new(100f, 100f);
    private static readonly ulong KeyLooperStartSec = SdkMath.Fnv1a64("top_p1_looper_start_sec");
    private static readonly ulong KeyLooperOrdersPacked = SdkMath.Fnv1a64("top_p1_looper_orders");

    private readonly byte[] _playerOrder = new byte[8];
    private readonly Vector2[] _towers = new Vector2[8];
    private readonly float[] _towerSpawnSec = new float[8];
    private int _towerCount;
    private PartyBitMask _tetheredMask;
    private float _looperStartSec;
    private float _nextWaveResolveSec;
    private bool _hasStartSec;

    /// <summary>构造 TOP P1 循环程序组件。</summary>
    public TopP1ProgramLoopComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>已完成结算的塔数量（0..8）。</summary>
    public int NumTowersDone { get; private set; }

    /// <summary>已完成结算的连线数量（0..8）。</summary>
    public int NumTethersDone { get; private set; }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_playerOrder, 0, _playerOrder.Length);
        Array.Clear(_towers, 0, _towers.Length);
        Array.Clear(_towerSpawnSec, 0, _towerSpawnSec.Length);
        _towerCount = 0;
        _tetheredMask = PartyBitMask.Empty;
        _looperStartSec = 0f;
        _nextWaveResolveSec = 0f;
        _hasStartSec = false;
        NumTowersDone = 0;
        NumTethersDone = 0;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)TOPModule.Aid.ProgramLoop)
        {
            _looperStartSec = nowSec;
            _hasStartSec = true;
            _nextWaveResolveSec = nowSec + 18f;
            Blackboard.SetFloat(KeyLooperStartSec, nowSec);
        }
        else if (cast.ActionId == (uint)TOPModule.Aid.Blaster)
        {
            if (!_hasStartSec)
            {
                _looperStartSec = nowSec;
                _hasStartSec = true;
                Blackboard.SetFloat(KeyLooperStartSec, nowSec);
            }
            _nextWaveResolveSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 7.9f;
        }
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        byte order = status.StatusId switch
        {
            (uint)TOPModule.Sid.InLine1 => 1,
            (uint)TOPModule.Sid.InLine2 => 2,
            (uint)TOPModule.Sid.InLine3 => 3,
            (uint)TOPModule.Sid.InLine4 => 4,
            _ => 0
        };
        if (order == 0)
            return;

        if (!_hasStartSec)
        {
            _looperStartSec = nowSec;
            _hasStartSec = true;
            Blackboard.SetFloat(KeyLooperStartSec, nowSec);
        }

        var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
        if ((uint)slot < 8u)
        {
            _playerOrder[slot] = order;
            PersistOrdersToBlackboard();
        }
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId == (uint)TOPModule.Oid.Tower2 && _towerCount < _towers.Length)
        {
            _towers[_towerCount] = actor.PosXZ;
            _towerSpawnSec[_towerCount] = nowSec;
            _towerCount++;
            if (!_hasStartSec)
            {
                _looperStartSec = nowSec;
                _hasStartSec = true;
                Blackboard.SetFloat(KeyLooperStartSec, nowSec);
            }
        }
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId != (uint)TOPModule.TetherId.Blaster)
            return;

        var slot = source.PartySlot >= 0 ? source.PartySlot : (source.IsPlayer ? 0 : -1);
        if ((uint)slot < 8u)
            _tetheredMask = _tetheredMask.With(slot);
    }

    /// <inheritdoc />
    public override void OnUntethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId != 0u && tether.TetherId != (uint)TOPModule.TetherId.Blaster)
            return;

        var slot = source.PartySlot >= 0 ? source.PartySlot : (source.IsPlayer ? 0 : -1);
        if ((uint)slot < 8u)
            _tetheredMask = _tetheredMask.Without(slot);
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        switch (cast.ActionId)
        {
            case (uint)TOPModule.Aid.StorageViolation1:
            case (uint)TOPModule.Aid.StorageViolationObliteration:
                NumTowersDone++;
                if ((NumTowersDone & 1) == 0)
                    _nextWaveResolveSec = nowSec + 9f;
                break;
            case (uint)TOPModule.Aid.BlasterAOE:
                NumTethersDone++;
                break;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = 0; i < world.Statuses.Length; i++)
        {
            var st = world.Statuses[i];
            byte order = st.StatusId switch
            {
                (uint)TOPModule.Sid.InLine1 => 1,
                (uint)TOPModule.Sid.InLine2 => 2,
                (uint)TOPModule.Sid.InLine3 => 3,
                (uint)TOPModule.Sid.InLine4 => 4,
                _ => 0
            };
            if (order != 0 && world.TryFindPartySlot(st.TargetEntityId, out var slot) && (uint)slot < 8u)
            {
                if (_playerOrder[slot] != order)
                {
                    _playerOrder[slot] = order;
                    PersistOrdersToBlackboard();
                }
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;
        var baseStart = _hasStartSec ? _looperStartSec : nowSec;

        // 跨阶段 63s 疾跑预留声明：Looper 期间严禁误交疾跑，把疾跑留给 63s 后的 Pantokrator 连续切边窗口！
        var reserveStart = baseStart + PantokratorSprintReserveDelaySec;
        if (reserveStart > nowSec + 1f)
        {
            sink.SubmitSprintWindow(new SdkSprintWindowSpec
            {
                WindowId = 0x7B0Bu,
                Priority = SdkSprintPriority.MandatoryHard,
                StartSec = reserveStart,
                EndSec = reserveStart + 10f,
                MinDistanceYalms = 24f,
                ReasonCode = "top_p1_pantokrator_reserve_63s"
            });
        }

        if (NumTowersDone >= 8 && NumTethersDone >= 8)
            return;

        var center = world.Arena.Shape != SdkArenaShape.Unbounded ? world.Arena.CenterXZ : ArenaCenter;
        var roundIdx = Math.Clamp(NumTowersDone >> 1, 0, 3);
        var nextTowerOrder = roundIdx + 1;
        var nextTetherOrder = ((roundIdx + 2) & 3) + 1;
        var resolveSec = _nextWaveResolveSec > nowSec ? _nextWaveResolveSec : nowSec + 6f;

        var strategy = Module.ActiveStrategy;
        var useStandardPriority = strategy.IsOption(TOPModule.OptP1LooperPriority, "MTSTH1H2D1D2D3D4");
        var selfSlot = world.PlayerSlot;
        var selfOrder = (uint)selfSlot < 8u ? _playerOrder[selfSlot] : (byte)0;
        var selfPos = world.GetPartyPosition(selfSlot);
        if (selfPos == PartyPosition.None)
            selfPos = world.Player.PartyPosition;

        var slots = default(SdkSlotBuffer8);
        byte slotCount = 0;

        // 当前轮次的 2 座塔（若已生成）按策略优先级排序后加入 8 人槽位分配并标注 SlotUptimeAffinity。
        var startTowerIdx = Math.Min(NumTowersDone, Math.Max(0, _towerCount - 2));
        var activeTowers = Math.Min(2, Math.Max(0, _towerCount - startTowerIdx));
        var firstTowerPos = activeTowers > 0 ? _towers[startTowerIdx] : center;
        var secondTowerPos = activeTowers > 1 ? _towers[startTowerIdx + 1] : firstTowerPos;
        var flipTowerOrder = activeTowers == 2 && ((!strategy.PreferClockwise && firstTowerPos.Y < secondTowerPos.Y)
            || (useStandardPriority && firstTowerPos.Y > secondTowerPos.Y));

        for (var i = 0; i < activeTowers; i++)
        {
            var towerIdx = flipTowerOrder ? (1 - i) : i;
            var towerPos = _towers[startTowerIdx + towerIdx];
            var prefPos = useStandardPriority
                ? (i == 0 ? PartyPosition.MT : PartyPosition.ST)
                : (i == 0 ? PartyPosition.H1 : PartyPosition.MT);
            slots[slotCount] = new SdkSlotCandidate
            {
                SlotIndex = slotCount,
                AnchorXZ = towerPos,
                CoreRadiusYalms = TowerRadius,
                PairGroupId = (byte)nextTowerOrder,
                PreferredPosition = prefPos,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true,
                UptimeAffinity = i == 0 ? SlotUptimeAffinity.MeleeMaxUptime : SlotUptimeAffinity.CasterLowMove
            };
            slotCount++;

            sink.SubmitRadarMarker(new SdkRadarMarkerSpec
            {
                Id = (uint)(0x7B0400 + (roundIdx * 4) + i),
                Kind = SdkRadarMarkerKind.CircleRing,
                PosXZ = towerPos,
                RadiusYalms = TowerRadius,
                Label = i == 0 ? "TWR-1" : "TWR-2",
                ExpiresAtSec = resolveSec + 0.5f
            });

            if (selfOrder != 0 && selfOrder != nextTowerOrder)
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    towerPos,
                    TowerRadius,
                    nowSec,
                    resolveSec,
                    id: (uint)(0x7B0410 + i),
                    dangerWeight: 2.5f));
            }
        }

        // 添加 2 个安全连线外侧拉线点（避开当前塔方位，远敏外圈优先 OuterBait）。
        var cwSign = strategy.PreferClockwise ? 1f : -1f;
        for (var k = 0; k < 2 && slotCount < 8; k++)
        {
            var angle = ((k == 0 ? MathF.PI * 0.5f : -MathF.PI * 0.5f) + (roundIdx * MathF.PI * 0.25f)) * cwSign;
            var spot = center + (SdkMath.DirectionFromFacing(angle) * 18f);
            slots[slotCount] = new SdkSlotCandidate
            {
                SlotIndex = slotCount,
                AnchorXZ = spot,
                CoreRadiusYalms = 1.5f,
                PairGroupId = (byte)nextTetherOrder,
                PreferredPosition = k == 0 ? PartyPosition.D3 : PartyPosition.D4,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true,
                UptimeAffinity = k == 0 ? SlotUptimeAffinity.OuterBait : SlotUptimeAffinity.RangedFlex
            };
            slotCount++;
        }

        if (slotCount > 0)
        {
            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = (uint)TOPModule.Aid.ProgramLoop,
                StageIndex = (byte)roundIdx,
                Mode = SdkSlotAssignmentMode.PriorityQueue,
                SlotCount = slotCount,
                Slots = slots,
                ResolveAtSec = resolveSec,
                AllowedPartyMask = PartyBitMask.All8
            });
        }

        // 自身任务目标：根据同号两人按 p1.looper_priority 优先级比较决定踩塔/拉线槽位。
        var selfIsHigherPriorityInPair = IsHigherPriorityInSameOrderPair(in world, selfSlot, selfOrder, selfPos, useStandardPriority);
        if (selfOrder == nextTowerOrder && activeTowers > 0)
        {
            var chosenSlotIdx = selfIsHigherPriorityInPair ? 0 : Math.Min(1, activeTowers - 1);
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.SoakDisk,
                TargetXZ = slots[chosenSlotIdx].AnchorXZ,
                RadiusYalms = TowerRadius,
                Weight = 12f,
                StartSec = nowSec,
                EndSec = resolveSec,
                DeadbandYalms = 0.35f,
                IsMandatory = true
            });
        }
        else if (selfOrder == nextTetherOrder)
        {
            var tetherIdx = activeTowers + (selfIsHigherPriorityInPair ? 0 : 1);
            var tetherSpot = slots[Math.Min((int)slotCount - 1, tetherIdx)].AnchorXZ;
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.PointAnchor,
                TargetXZ = tetherSpot,
                RadiusYalms = 1.2f,
                Weight = 11f,
                StartSec = nowSec,
                EndSec = resolveSec,
                DeadbandYalms = 0.35f,
                IsMandatory = true
            });

            sink.SubmitCoupledBand(new SdkCoupledBandSpec
            {
                RuleId = (uint)TOPModule.Aid.BlasterAOE,
                Kind = SdkCoupledBandKind.PairDistanceBand,
                AnchorXZ = center,
                MinDistanceYalms = TetherAoeRadius + 1f,
                MaxDistanceYalms = 19.5f,
                StartSec = nowSec,
                EndSec = resolveSec,
                Weight = 7f
            });
        }

        // 其他连线目标的 15y Blaster 范围危险区。
        for (var s = 0; s < world.Party.Length; s++)
        {
            var member = world.Party[s];
            var mSlot = member.PartySlot >= 0 ? member.PartySlot : s;
            if (!_tetheredMask.Has(mSlot) || member.EntityId == world.Player.EntityId)
                continue;

            sink.SubmitHazard(SdkHazardSpec.Circle(
                member.PosXZ,
                TetherAoeRadius,
                nowSec,
                resolveSec,
                SdkHazardCertainty.AllyOwnedDynamic,
                member.EntityId,
                (uint)(0x7B0A00 + mSlot),
                dangerWeight: 4f));
        }
    }

    private bool IsHigherPriorityInSameOrderPair(
        in EncounterWorldView world,
        int selfSlot,
        byte selfOrder,
        PartyPosition selfPos,
        bool useStandardPriority)
    {
        if (selfOrder == 0)
            return (selfSlot & 1) == 0;

        var selfRank = GetLooperPriorityRank(selfPos, useStandardPriority, selfSlot);
        for (var i = 0; i < 8; i++)
        {
            if (i == selfSlot || _playerOrder[i] != selfOrder)
                continue;

            var partnerPos = world.GetPartyPosition(i);
            var partnerRank = GetLooperPriorityRank(partnerPos, useStandardPriority, i);
            return selfRank < partnerRank || (selfRank == partnerRank && selfSlot < i);
        }

        return (selfSlot & 1) == 0;
    }

    private static int GetLooperPriorityRank(PartyPosition pos, bool useStandardPriority, int fallbackSlot)
    {
        if (pos == PartyPosition.None)
            return fallbackSlot >= 0 ? fallbackSlot : 4;

        if (useStandardPriority)
        {
            return pos switch
            {
                PartyPosition.MT => 0,
                PartyPosition.ST => 1,
                PartyPosition.H1 => 2,
                PartyPosition.H2 => 3,
                PartyPosition.D1 => 4,
                PartyPosition.D2 => 5,
                PartyPosition.D3 => 6,
                PartyPosition.D4 => 7,
                _ => 4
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
            _ => 4
        };
    }

    private void PersistOrdersToBlackboard()
    {
        long packed = 0L;
        for (var i = 0; i < 8; i++)
            packed |= ((long)(_playerOrder[i] & 0xF)) << (i * 4);
        Blackboard.SetInt64(KeyLooperOrdersPacked, packed);
    }
}

/// <summary>
/// TOP P1 龙神（Pantokrator）组件：
/// 驱动 4 轮分散/分摊波次（<see cref="SdkDebuffWaveSpec"/>）、喷火扇形与追踪导弹穿尾行进波（<see cref="SdkTrailingWaveSpec"/>，收到 <see cref="TOPModule.Aid.BallisticImpact"/>/<see cref="TOPModule.Aid.FlameThrowerFirst"/>/<see cref="TOPModule.Aid.FlameThrowerRest"/> ActionEffect 立即解封），并开启强制疾跑窗口。
/// </summary>
internal sealed class TopP1PantokratorComponent : EncounterComponent
{
    private const int MaxActiveFlames = 8;
    private const int MaxActivePuddles = 16;
    private const float FlameRadius = 65f;
    private const float FlameHalfAngleRad = MathF.PI / 6f; // 30° 半角 = 60° 扇形
    private const float PuddleRadius = 5f;

    private struct FlameCast
    {
        public ulong CasterId;
        public Vector2 OriginXZ;
        public float FacingRad;
        public float StartSec;
        public float EndSec;
    }

    private struct PuddleCast
    {
        public ulong CasterId;
        public Vector2 OriginXZ;
        public float StartSec;
        public float EndSec;
    }

    private readonly FlameCast[] _flames = new FlameCast[MaxActiveFlames];
    private readonly PuddleCast[] _puddles = new PuddleCast[MaxActivePuddles];
    private readonly byte[] _orders = new byte[8];
    private int _flameCount;
    private int _puddleCount;

    private bool _pantokratorActive;
    private float _pantokratorStartSec;
    private float _lastActionEffectConfirmedSec;
    private Vector2 _lastTrailingOriginXZ;
    private Vector2 _trailingDirectionXZ = new(1f, 0f);
    private int _trailingStepsRemaining;

    /// <summary>构造 TOP P1 龙神组件。</summary>
    public TopP1PantokratorComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>已完成 GuidedMissile 分散结算计数。</summary>
    public int NumSpreadsDone { get; private set; }

    /// <summary>已完成 CondensedWaveCannon 分摊结算计数。</summary>
    public int NumStacksDone { get; private set; }

    /// <summary>最近一次穿尾 ActionEffect 实测解封时刻（秒）。</summary>
    public float LastActionEffectConfirmedSec => _lastActionEffectConfirmedSec;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_flames, 0, _flames.Length);
        Array.Clear(_puddles, 0, _puddles.Length);
        Array.Clear(_orders, 0, _orders.Length);
        _flameCount = 0;
        _puddleCount = 0;
        _pantokratorActive = false;
        _pantokratorStartSec = 0f;
        _lastActionEffectConfirmedSec = 0f;
        _lastTrailingOriginXZ = new Vector2(100f, 100f);
        _trailingDirectionXZ = new Vector2(1f, 0f);
        _trailingStepsRemaining = 0;
        NumSpreadsDone = 0;
        NumStacksDone = 0;
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        byte order = status.StatusId switch
        {
            (uint)TOPModule.Sid.InLine1 => 1,
            (uint)TOPModule.Sid.InLine2 => 2,
            (uint)TOPModule.Sid.InLine3 => 3,
            (uint)TOPModule.Sid.InLine4 => 4,
            _ => 0
        };
        if (order != 0)
        {
            var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
            if ((uint)slot < 8u)
                _orders[slot] = order;
        }
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        switch (cast.ActionId)
        {
            case (uint)TOPModule.Aid.Pantokrator:
                _pantokratorActive = true;
                _pantokratorStartSec = nowSec;
                _trailingStepsRemaining = 10;
                _lastTrailingOriginXZ = caster.PosXZ.LengthSquared() > 1f ? caster.PosXZ : new Vector2(100f, 100f);
                break;

            case (uint)TOPModule.Aid.FlameThrowerFirst:
            case (uint)TOPModule.Aid.FlameThrowerRest:
                _pantokratorActive = true;
                if (_pantokratorStartSec <= 0f)
                    _pantokratorStartSec = nowSec;
                if (_flameCount < MaxActiveFlames)
                {
                    var origin = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
                    _flames[_flameCount++] = new FlameCast
                    {
                        CasterId = caster.EntityId,
                        OriginXZ = origin,
                        FacingRad = cast.RotationRad,
                        StartSec = nowSec,
                        EndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f
                    };
                    var dir = SdkMath.DirectionFromFacing(cast.RotationRad);
                    _trailingDirectionXZ = new Vector2(-dir.Y, dir.X);
                    _lastTrailingOriginXZ = origin + (dir * 10f);
                    if (_trailingStepsRemaining <= 0)
                        _trailingStepsRemaining = 8;
                }
                break;

            case (uint)TOPModule.Aid.BallisticImpact:
                _pantokratorActive = true;
                if (_puddleCount < MaxActivePuddles)
                {
                    var loc = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
                    _puddles[_puddleCount++] = new PuddleCast
                    {
                        CasterId = caster.EntityId,
                        OriginXZ = loc,
                        StartSec = nowSec,
                        EndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 3f
                    };
                    var delta = loc - _lastTrailingOriginXZ;
                    if (delta.LengthSquared() > 0.25f)
                        _trailingDirectionXZ = Vector2.Normalize(delta);
                    _lastTrailingOriginXZ = loc;
                    if (_trailingStepsRemaining <= 0)
                        _trailingStepsRemaining = 8;
                }
                break;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)TOPModule.Aid.FlameThrowerFirst or (uint)TOPModule.Aid.FlameThrowerRest)
        {
            RemoveFlame(caster.EntityId);
        }
        else if (cast.ActionId == (uint)TOPModule.Aid.BallisticImpact)
        {
            RemovePuddle(caster.EntityId);
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        switch (cast.ActionId)
        {
            case (uint)TOPModule.Aid.BallisticImpact:
            case (uint)TOPModule.Aid.FlameThrowerFirst:
            case (uint)TOPModule.Aid.FlameThrowerRest:
                // 收到真实 ActionEffect 结算：立即更新实测解封时刻，允许后方穿尾切入！
                _lastActionEffectConfirmedSec = nowSec;
                if (cast.LocationXZ.LengthSquared() > 1e-4f)
                    _lastTrailingOriginXZ = cast.LocationXZ;
                if (_trailingStepsRemaining > 0)
                    _trailingStepsRemaining--;
                if (cast.ActionId == (uint)TOPModule.Aid.BallisticImpact)
                    RemovePuddle(caster.EntityId);
                else
                    RemoveFlame(caster.EntityId);
                break;

            case (uint)TOPModule.Aid.GuidedMissileKyrios:
                NumSpreadsDone++;
                break;

            case (uint)TOPModule.Aid.CondensedWaveCannonKyrios:
                NumStacksDone++;
                break;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _flameCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _flames[i].EndSec + 0.15f)
                RemoveFlameAt(i);
        }

        for (var i = _puddleCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _puddles[i].EndSec + 0.15f)
                RemovePuddleAt(i);
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_pantokratorActive && _flameCount == 0 && _puddleCount == 0)
            return;

        var nowSec = world.NowSec;

        // 1. 启用已预留的 Pantokrator 连续切边强制疾跑窗口。
        var sprintEnd = _pantokratorStartSec + 12f;
        if (nowSec <= sprintEnd)
        {
            sink.SubmitSprintWindow(new SdkSprintWindowSpec
            {
                WindowId = 0x7B0Bu,
                Priority = SdkSprintPriority.MandatoryHard,
                StartSec = _pantokratorStartSec,
                EndSec = sprintEnd,
                MinDistanceYalms = 24f,
                ReasonCode = "top_p1_pantokrator_active"
            });
        }

        // 2. 喷火扇形危险区（65y / 60°）。
        for (var i = 0; i < _flameCount; i++)
        {
            ref readonly var f = ref _flames[i];
            sink.SubmitHazard(SdkHazardSpec.Cone(
                f.OriginXZ,
                f.FacingRad,
                FlameRadius,
                FlameHalfAngleRad,
                f.StartSec,
                f.EndSec,
                id: (uint)(0x7B0D00 + i),
                dangerWeight: 3f,
                isRotating: true,
                angularVelocityRadPerSec: MathF.PI / 18f,
                motionRefSec: nowSec));
        }

        // 3. 弹道黄圈危险区（5y 穿尾波，带 ActionEffect 实测确认戳）。
        var earliestPuddleSec = float.MaxValue;
        for (var i = 0; i < _puddleCount; i++)
        {
            ref readonly var p = ref _puddles[i];
            if (p.EndSec < earliestPuddleSec)
                earliestPuddleSec = p.EndSec;

            sink.SubmitHazard(SdkHazardSpec.Circle(
                p.OriginXZ,
                PuddleRadius,
                p.StartSec,
                p.EndSec,
                id: (uint)(0x7B0C00 + i),
                dangerWeight: 2.5f,
                isTrailingWave: true,
                actionEffectConfirmedAtSec: _lastActionEffectConfirmedSec));
        }

        // 4. 提交穿尾行进波规约（ActionEffect 实测解封）。
        if (_trailingStepsRemaining > 0)
        {
            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = (uint)TOPModule.Aid.BallisticImpact,
                OriginXZ = _lastTrailingOriginXZ,
                DirectionXZ = _trailingDirectionXZ,
                RadiusYalms = PuddleRadius,
                StepDistanceYalms = 5.5f,
                IntervalSec = 1.5f,
                FirstHitAtSec = earliestPuddleSec < float.MaxValue ? earliestPuddleSec : nowSec + 1.5f,
                RemainingSteps = _trailingStepsRemaining,
                ActionEffectConfirmedAtSec = _lastActionEffectConfirmedSec
            });
        }

        // 5. 4 轮分散（GuidedMissile）与分摊（CondensedWaveCannon）Debuff 波次。
        var spreadOrder = NumSpreadsDone < 8 ? (NumSpreadsDone >> 1) + 1 : 0;
        if (spreadOrder > 0)
        {
            var spreadMask = PartyBitMask.Empty;
            var stackOrder = ((spreadOrder + 1) & 3) + 1;
            var stackMask = PartyBitMask.Empty;
            for (var s = 0; s < 8; s++)
            {
                if (_orders[s] == spreadOrder)
                    spreadMask = spreadMask.With(s);
                else if (_orders[s] == stackOrder)
                    stackMask = stackMask.With(s);
            }

            if (!spreadMask.IsEmpty)
            {
                sink.SubmitDebuffWave(new SdkDebuffWaveSpec
                {
                    WaveId = (uint)(0x7B0E00 + spreadOrder),
                    StatusId = (uint)TOPModule.Sid.InLine1 + (uint)(spreadOrder - 1),
                    AffectedPartyMask = spreadMask,
                    RadiusYalms = 5f,
                    ResolveAtSec = nowSec + 4f,
                    RequiresSpread = true
                });
            }

            if (!stackMask.IsEmpty)
            {
                sink.SubmitDebuffWave(new SdkDebuffWaveSpec
                {
                    WaveId = (uint)(0x7B0F00 + stackOrder),
                    StatusId = (uint)TOPModule.Sid.InLine1 + (uint)(stackOrder - 1),
                    AffectedPartyMask = stackMask,
                    RadiusYalms = 3f,
                    ResolveAtSec = nowSec + 4f,
                    RequiresStack = true
                });
            }
        }
    }

    private void RemoveFlame(ulong casterId)
    {
        for (var i = _flameCount - 1; i >= 0; i--)
        {
            if (_flames[i].CasterId == casterId)
                RemoveFlameAt(i);
        }
    }

    private void RemoveFlameAt(int index)
    {
        var rem = _flameCount - index - 1;
        if (rem > 0)
            Array.Copy(_flames, index + 1, _flames, index, rem);
        _flames[--_flameCount] = default;
    }

    private void RemovePuddle(ulong casterId)
    {
        for (var i = _puddleCount - 1; i >= 0; i--)
        {
            if (_puddles[i].CasterId == casterId)
                RemovePuddleAt(i);
        }
    }

    private void RemovePuddleAt(int index)
    {
        var rem = _puddleCount - index - 1;
        if (rem > 0)
            Array.Copy(_puddles, index + 1, _puddles, index, rem);
        _puddles[--_puddleCount] = default;
    }
}

/// <summary>
/// TOP P2 协同程序（Party Synergy）组件：
/// 1) ○×△□ 4 对符号配对（<see cref="SdkSlotAssignmentMode.SymbolPairing"/>）；
/// 2) Mid Glitch [20, 26]y / Remote Glitch >= 35y 双边距离带（<see cref="SdkCoupledBandSpec"/>）；
/// 3) 左右刀 / 钢铁月环十字分身投影（<see cref="SdkCloneProjectionSpec"/>）+ 光眼激光与南北眼凝视（<see cref="SdkKinematicsKind.Gaze"/>）+ Discharger 击退。
/// </summary>
internal sealed class TopP2PartySynergyComponent : EncounterComponent
{
    private const float MidGlitchMinYalms = 20f;
    private const float MidGlitchMaxYalms = 26f;
    private const float RemoteGlitchMinYalms = 35f;

    private static readonly Vector2 ArenaCenter = new(100f, 100f);
    private static readonly ulong KeyP2Glitch = SdkMath.Fnv1a64("top_p2_glitch");
    private static readonly ulong KeyP2OpticalPos = SdkMath.Fnv1a64("top_p2_optical_pos");

    private struct CloneAoe
    {
        public ulong CloneId;
        public Vector2 OriginXZ;
        public float FacingRad;
        public SdkHazardShape Shape;
        public float Param1;
        public float Param2;
        public float Param3;
        public float ResolveSec;
    }

    private readonly SdkPairSymbol[] _symbols = new SdkPairSymbol[8];
    private readonly int[] _partnerSlot = new int[8];
    private readonly CloneAoe[] _cloneAoes = new CloneAoe[8];
    private int _cloneAoeCount;

    private int _activeGlitch; // 0 = Unknown, 1 = Mid, 2 = Remote
    private bool _hasOpticalEye;
    private Vector2 _opticalEyePosXZ;
    private float _opticalEyeFacingRad;
    private float _opticalLaserEndSec;
    private bool _opticalLaserActive;
    private bool _gazeActive;
    private float _gazeEndSec;
    private bool _dischargerActive;
    private float _dischargerEndSec;
    private float _synergyResolveSec;

    /// <summary>构造 TOP P2 协同程序组件。</summary>
    public TopP2PartySynergyComponent(EncounterModule module)
        : base(module)
    {
        Array.Fill(_partnerSlot, -1);
    }

    /// <summary>当前生效的 Glitch 类型（0=未知, 1=Mid [20,26]y, 2=Remote >=35y）。</summary>
    public int ActiveGlitch => _activeGlitch;

    /// <summary>当前是否已记录光眼方位。</summary>
    public bool HasOpticalEye => _hasOpticalEye;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_symbols, 0, _symbols.Length);
        Array.Fill(_partnerSlot, -1);
        Array.Clear(_cloneAoes, 0, _cloneAoes.Length);
        _cloneAoeCount = 0;
        _activeGlitch = 0;
        _hasOpticalEye = false;
        _opticalEyePosXZ = Vector2.Zero;
        _opticalEyeFacingRad = 0f;
        _opticalLaserEndSec = 0f;
        _opticalLaserActive = false;
        _gazeActive = false;
        _gazeEndSec = 0f;
        _dischargerActive = false;
        _dischargerEndSec = 0f;
        _synergyResolveSec = 0f;
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == (uint)TOPModule.Sid.MidGlitch)
        {
            _activeGlitch = 1;
            _synergyResolveSec = nowSec + MathF.Max(4f, status.RemainingSec);
            Blackboard.SetInt64(KeyP2Glitch, 1L);
        }
        else if (status.StatusId == (uint)TOPModule.Sid.RemoteGlitch)
        {
            _activeGlitch = 2;
            _synergyResolveSec = nowSec + MathF.Max(4f, status.RemainingSec);
            Blackboard.SetInt64(KeyP2Glitch, 2L);
        }
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        var sym = iconId switch
        {
            (uint)TOPModule.IconId.PartySynergyCircle => SdkPairSymbol.Circle,
            (uint)TOPModule.IconId.PartySynergyCross => SdkPairSymbol.Cross,
            (uint)TOPModule.IconId.PartySynergyTriangle => SdkPairSymbol.Triangle,
            (uint)TOPModule.IconId.PartySynergySquare => SdkPairSymbol.Square,
            _ => SdkPairSymbol.None
        };
        if (sym == SdkPairSymbol.None)
            return;

        var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
        if ((uint)slot < 8u)
        {
            _symbols[slot] = sym;
            RebuildPartnersFromSymbols();
            if (_synergyResolveSec <= nowSec)
                _synergyResolveSec = nowSec + 10f;
        }
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId != (uint)TOPModule.TetherId.PartySynergy)
            return;

        var s1 = source.PartySlot;
        if ((uint)s1 < 8u && tether.TargetEntityId != 0UL)
        {
            // 若已知另一端槽位将在 Update 补齐。
            if (_synergyResolveSec <= nowSec)
                _synergyResolveSec = nowSec + 10f;
        }
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId == (uint)TOPModule.Oid.OpticalUnit)
        {
            _hasOpticalEye = true;
            _opticalEyePosXZ = actor.PosXZ;
            _opticalEyeFacingRad = actor.FacingRad;
            _gazeActive = true;
            _gazeEndSec = nowSec + 6.5f;
            Blackboard.SetVector2(KeyP2OpticalPos, actor.PosXZ);
        }
    }

    /// <inheritdoc />
    public override void OnActorPlayActionTimeline(in EncounterActor actor, ushort timelineId, float nowSec)
    {
        if (timelineId != 0x1E43)
            return;

        var resolveSec = nowSec + 5.1f;
        if (actor.DataId == (uint)TOPModule.Oid.OmegaMHelper)
        {
            if (actor.ModelState == 4)
                AddCloneAoe(actor.EntityId, actor.PosXZ, actor.FacingRad, SdkHazardShape.Donut, 40f, 10f, 0f, resolveSec);
            else
                AddCloneAoe(actor.EntityId, actor.PosXZ, actor.FacingRad, SdkHazardShape.Circle, 10f, 0f, 0f, resolveSec);
        }
        else if (actor.DataId == (uint)TOPModule.Oid.OmegaFHelper)
        {
            if (actor.ModelState == 4)
            {
                // 左右刀（SuperliminalSteel）
                AddCloneAoe(actor.EntityId, actor.PosXZ, SdkMath.NormalizeSignedAngle(actor.FacingRad + (MathF.PI * 0.5f)), SdkHazardShape.Rect, 40f, 40f, -4f, resolveSec);
                AddCloneAoe(actor.EntityId, actor.PosXZ, SdkMath.NormalizeSignedAngle(actor.FacingRad - (MathF.PI * 0.5f)), SdkHazardShape.Rect, 40f, 40f, -4f, resolveSec);
            }
            else
            {
                AddCloneAoe(actor.EntityId, actor.PosXZ, actor.FacingRad, SdkHazardShape.Cross, 100f, 5f, 0f, resolveSec);
            }
        }
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        var endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f;
        switch (cast.ActionId)
        {
            case (uint)TOPModule.Aid.OpticalLaser:
                _hasOpticalEye = true;
                _opticalEyePosXZ = caster.PosXZ;
                _opticalEyeFacingRad = cast.RotationRad;
                _opticalLaserActive = true;
                _opticalLaserEndSec = endSec;
                _gazeActive = true;
                _gazeEndSec = endSec;
                Blackboard.SetVector2(KeyP2OpticalPos, caster.PosXZ);
                break;

            case (uint)TOPModule.Aid.BeyondStrength:
                AddCloneAoe(caster.EntityId, caster.PosXZ, cast.RotationRad, SdkHazardShape.Donut, 40f, 10f, 0f, endSec);
                break;

            case (uint)TOPModule.Aid.EfficientBladework:
                AddCloneAoe(caster.EntityId, caster.PosXZ, cast.RotationRad, SdkHazardShape.Circle, 10f, 0f, 0f, endSec);
                break;

            case (uint)TOPModule.Aid.SuperliminalSteelL:
            case (uint)TOPModule.Aid.SuperliminalSteelR:
                AddCloneAoe(caster.EntityId, caster.PosXZ, cast.RotationRad, SdkHazardShape.Rect, 80f, 18f, 0f, endSec);
                break;

            case (uint)TOPModule.Aid.SuperliminalSteel:
                AddCloneAoe(caster.EntityId, caster.PosXZ, SdkMath.NormalizeSignedAngle(cast.RotationRad + (MathF.PI * 0.5f)), SdkHazardShape.Rect, 40f, 40f, -4f, endSec);
                AddCloneAoe(caster.EntityId, caster.PosXZ, SdkMath.NormalizeSignedAngle(cast.RotationRad - (MathF.PI * 0.5f)), SdkHazardShape.Rect, 40f, 40f, -4f, endSec);
                break;

            case (uint)TOPModule.Aid.OptimizedBlizzard:
                AddCloneAoe(caster.EntityId, caster.PosXZ, cast.RotationRad, SdkHazardShape.Cross, 100f, 5f, 0f, endSec);
                break;

            case (uint)TOPModule.Aid.Discharger:
                _dischargerActive = true;
                _dischargerEndSec = endSec;
                break;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)TOPModule.Aid.OpticalLaser)
        {
            _opticalLaserActive = false;
            _gazeActive = false;
        }
        else if (cast.ActionId == (uint)TOPModule.Aid.Discharger)
        {
            _dischargerActive = false;
        }
        else if (cast.ActionId is (uint)TOPModule.Aid.BeyondStrength or (uint)TOPModule.Aid.EfficientBladework
            or (uint)TOPModule.Aid.SuperliminalSteel or (uint)TOPModule.Aid.SuperliminalSteelL
            or (uint)TOPModule.Aid.SuperliminalSteelR or (uint)TOPModule.Aid.OptimizedBlizzard)
        {
            _cloneAoeCount = 0;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        var nowSec = world.NowSec;
        for (var i = 0; i < world.Actors.Length; i++)
        {
            if (world.Actors[i].DataId == (uint)TOPModule.Oid.OpticalUnit)
            {
                _hasOpticalEye = true;
                _opticalEyePosXZ = world.Actors[i].PosXZ;
                _opticalEyeFacingRad = world.Actors[i].FacingRad;
                Blackboard.SetVector2(KeyP2OpticalPos, _opticalEyePosXZ);
                break;
            }
        }

        for (var i = 0; i < world.Statuses.Length; i++)
        {
            var st = world.Statuses[i];
            if (st.StatusId == (uint)TOPModule.Sid.MidGlitch && _activeGlitch == 0)
            {
                _activeGlitch = 1;
                _synergyResolveSec = nowSec + MathF.Max(4f, st.RemainingSec);
                Blackboard.SetInt64(KeyP2Glitch, 1L);
            }
            else if (st.StatusId == (uint)TOPModule.Sid.RemoteGlitch && _activeGlitch == 0)
            {
                _activeGlitch = 2;
                _synergyResolveSec = nowSec + MathF.Max(4f, st.RemainingSec);
                Blackboard.SetInt64(KeyP2Glitch, 2L);
            }
        }

        for (var i = _cloneAoeCount - 1; i >= 0; i--)
        {
            if (nowSec > _cloneAoes[i].ResolveSec + 0.15f)
            {
                var rem = _cloneAoeCount - i - 1;
                if (rem > 0)
                    Array.Copy(_cloneAoes, i + 1, _cloneAoes, i, rem);
                _cloneAoes[--_cloneAoeCount] = default;
            }
        }

        if (_opticalLaserActive && nowSec > _opticalLaserEndSec + 0.15f)
            _opticalLaserActive = false;
        if (_gazeActive && nowSec > _gazeEndSec + 0.15f)
            _gazeActive = false;
        if (_dischargerActive && nowSec > _dischargerEndSec + 0.15f)
            _dischargerActive = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;
        var center = world.Arena.Shape != SdkArenaShape.Unbounded ? world.Arena.CenterXZ : ArenaCenter;
        var resolveSec = _synergyResolveSec > nowSec ? _synergyResolveSec : nowSec + 5f;

        // 相对光眼北向坐标系（光眼位置指向中心反向为相对北）。
        var relNorth = _hasOpticalEye
            ? SdkMath.NormalizeOrDefault(_opticalEyePosXZ - center, new Vector2(0f, -1f))
            : new Vector2(0f, -1f);
        var relRight = new Vector2(-relNorth.Y, relNorth.X);

        // 1. ○×△□ 4 对符号配对槽位分配（SymbolPairing）。
        var hasAnySymbol = false;
        for (var i = 0; i < 8; i++)
        {
            if (_symbols[i] != SdkPairSymbol.None)
            {
                hasAnySymbol = true;
                break;
            }
        }

        if (hasAnySymbol || _activeGlitch != 0)
        {
            var strategy = Module.ActiveStrategy;
            var isAllFlex = strategy.IsOption(TOPModule.OptP2PsGlitchSwap, "AllFlex");
            var roleOrder = strategy.RolePriorityOrder;
            var isRemote = _activeGlitch == 2;
            var slots = default(SdkSlotBuffer8);

            // SouthPairSwap（CN-Moogle）: ×□○△ 经典排列；AllFlex（CN-Wild / JP-Game8）: ○△□× 全员顺位自适应。
            var orderedSymbols = isAllFlex
                ? (SdkPairSymbol.Circle, SdkPairSymbol.Triangle, SdkPairSymbol.Square, SdkPairSymbol.Cross)
                : (SdkPairSymbol.Cross, SdkPairSymbol.Square, SdkPairSymbol.Circle, SdkPairSymbol.Triangle);

            for (var pairIdx = 0; pairIdx < 4; pairIdx++)
            {
                var sym = pairIdx switch
                {
                    0 => orderedSymbols.Item1,
                    1 => orderedSymbols.Item2,
                    2 => orderedSymbols.Item3,
                    _ => orderedSymbols.Item4
                };

                var northOffset = (1.5f - pairIdx) * (isAllFlex ? 7.5f : 8.5f);
                var lateral = isRemote && pairIdx is 1 or 2
                    ? 18.2f
                    : (isAllFlex && pairIdx is 1 or 2 ? 10.2f : 11.2f);
                var sideSign = strategy.PreferClockwise ? 1f : -1f;

                var g1Pos = center + (relNorth * northOffset) - (relRight * (lateral * sideSign));
                var g2NorthOffset = isRemote
                    ? (isAllFlex ? -(1.5f - pairIdx) * 7.5f : (pairIdx - 1.5f) * 8.5f)
                    : northOffset;
                var g2Pos = center + (relNorth * g2NorthOffset) + (relRight * (lateral * sideSign));

                var leftSlotIdx = (byte)(pairIdx * 2);
                var rightSlotIdx = (byte)((pairIdx * 2) + 1);
                var leftPref = roleOrder[pairIdx];
                var rightPref = roleOrder[pairIdx + 4];
                var pairAffinity = pairIdx is 1 or 2
                    ? SlotUptimeAffinity.MeleeMaxUptime
                    : (pairIdx == 0 ? SlotUptimeAffinity.CasterLowMove : SlotUptimeAffinity.OuterBait);

                slots[leftSlotIdx] = new SdkSlotCandidate
                {
                    SlotIndex = leftSlotIdx,
                    AnchorXZ = g1Pos,
                    CoreRadiusYalms = 1.5f,
                    Symbol = sym,
                    PairGroupId = (byte)pairIdx,
                    PreferredPosition = leftPref,
                    AllowedPositions = PartyPositionMask.All,
                    IsVitalSlot = true,
                    UptimeAffinity = pairAffinity
                };
                slots[rightSlotIdx] = new SdkSlotCandidate
                {
                    SlotIndex = rightSlotIdx,
                    AnchorXZ = g2Pos,
                    CoreRadiusYalms = 1.5f,
                    Symbol = sym,
                    PairGroupId = (byte)pairIdx,
                    PreferredPosition = rightPref,
                    AllowedPositions = PartyPositionMask.All,
                    IsVitalSlot = true,
                    UptimeAffinity = pairAffinity
                };
            }

            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = (uint)TOPModule.Aid.PartySynergyM,
                StageIndex = 0,
                Mode = SdkSlotAssignmentMode.SymbolPairing,
                SlotCount = 8,
                Slots = slots,
                ResolveAtSec = resolveSec,
                AllowedPartyMask = PartyBitMask.All8
            });
        }

        // 2. Mid Glitch [20, 26]y / Remote Glitch >= 35y 双边连线距离带约束。
        var selfSlot = world.PlayerSlot;
        if (_activeGlitch != 0)
        {
            var partnerIdx = (uint)selfSlot < 8u ? _partnerSlot[selfSlot] : -1;
            ulong partnerId = 0UL;
            var partnerPos = center;
            if (partnerIdx >= 0 && world.TryGetPartyMember(partnerIdx, out var partner))
            {
                partnerId = partner.EntityId;
                partnerPos = partner.PosXZ;
            }
            else if (world.Party.Length > 1)
            {
                // 若测试未显式配满 8 人符号，退回首位非自身队友作为搭档。
                for (var i = 0; i < world.Party.Length; i++)
                {
                    if (world.Party[i].EntityId != world.Player.EntityId)
                    {
                        partnerId = world.Party[i].EntityId;
                        partnerPos = world.Party[i].PosXZ;
                        break;
                    }
                }
            }

            var isRemote = _activeGlitch == 2;
            sink.SubmitCoupledBand(new SdkCoupledBandSpec
            {
                RuleId = isRemote ? (uint)TOPModule.Sid.RemoteGlitch : (uint)TOPModule.Sid.MidGlitch,
                Kind = SdkCoupledBandKind.PairDistanceBand,
                PartnerEntityId = partnerId,
                AnchorXZ = partnerPos,
                MinDistanceYalms = isRemote ? RemoteGlitchMinYalms : MidGlitchMinYalms,
                MaxDistanceYalms = isRemote ? 0f : MidGlitchMaxYalms,
                StartSec = nowSec,
                EndSec = resolveSec,
                Weight = 12f
            });

            if (isRemote && Vector2.Distance(world.Player.PosXZ, partnerPos) < RemoteGlitchMinYalms)
            {
                sink.SubmitSprintWindow(new SdkSprintWindowSpec
                {
                    WindowId = (uint)TOPModule.Sid.RemoteGlitch,
                    Priority = SdkSprintPriority.MandatoryHard,
                    StartSec = nowSec,
                    EndSec = resolveSec,
                    MinDistanceYalms = 18f,
                    ReasonCode = "top_p2_remote_glitch_stretch"
                });
            }
        }

        // 3. 分身左右刀 / 钢铁 / 月环 / 十字投影危险区。
        for (var i = 0; i < _cloneAoeCount; i++)
        {
            ref readonly var c = ref _cloneAoes[i];
            sink.SubmitCloneProjection(new SdkCloneProjectionSpec
            {
                CloneEntityId = c.CloneId,
                SourceEntityId = c.CloneId,
                OriginXZ = c.OriginXZ,
                FacingRad = c.FacingRad,
                Shape = c.Shape,
                Param1 = c.Param1,
                Param2 = c.Param2,
                Param3 = c.Param3,
                ResolveAtSec = c.ResolveSec
            });

            sink.SubmitHazard(new SdkHazardSpec
            {
                Id = (uint)(0x7B2500 + i),
                Shape = c.Shape,
                Certainty = SdkHazardCertainty.DeterministicStatic,
                OriginXZ = c.OriginXZ,
                FacingRad = c.FacingRad,
                Param1 = c.Param1,
                Param2 = c.Param2,
                Param3 = c.Param3,
                OwnerEntityId = c.CloneId,
                StartSec = nowSec,
                EndSec = c.ResolveSec,
                DangerWeight = 3f
            });
        }

        // 4. 光眼激光与南北眼凝视背对。
        if (_opticalLaserActive && _hasOpticalEye)
        {
            sink.SubmitHazard(SdkHazardSpec.Rect(
                _opticalEyePosXZ,
                _opticalEyeFacingRad,
                100f,
                8f,
                nowSec,
                _opticalLaserEndSec,
                id: (uint)TOPModule.Aid.OpticalLaser,
                dangerWeight: 4f));
        }

        if (_gazeActive && _hasOpticalEye)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Gaze,
                OriginXZ = _opticalEyePosXZ,
                StartSec = nowSec,
                EndSec = _gazeEndSec,
                TargetPartyMask = PartyBitMask.All8
            });
        }

        // 5. Discharger 击退（13y 径向）。
        if (_dischargerActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Knockback,
                OriginXZ = center,
                DistanceYalms = 13f,
                StartSec = nowSec,
                EndSec = _dischargerEndSec,
                IsRadial = true,
                ImmuneCanNegate = true,
                TargetPartyMask = PartyBitMask.All8
            });
        }
    }

    private void AddCloneAoe(
        ulong cloneId,
        Vector2 originXZ,
        float facingRad,
        SdkHazardShape shape,
        float p1,
        float p2,
        float p3,
        float resolveSec)
    {
        if (_cloneAoeCount >= _cloneAoes.Length)
            return;

        _cloneAoes[_cloneAoeCount++] = new CloneAoe
        {
            CloneId = cloneId,
            OriginXZ = originXZ,
            FacingRad = facingRad,
            Shape = shape,
            Param1 = p1,
            Param2 = p2,
            Param3 = p3,
            ResolveSec = resolveSec
        };
    }

    private void RebuildPartnersFromSymbols()
    {
        Array.Fill(_partnerSlot, -1);
        for (var i = 0; i < 8; i++)
        {
            if (_symbols[i] == SdkPairSymbol.None)
                continue;
            for (var j = i + 1; j < 8; j++)
            {
                if (_symbols[j] == _symbols[i])
                {
                    _partnerSlot[i] = j;
                    _partnerSlot[j] = i;
                    break;
                }
            }
        }
    }
}
