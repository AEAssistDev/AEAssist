using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// FRU P1 乌托邦天空（Utopian Sky）组件：
/// 追踪 3 个雾龙/分身（<see cref="FRUModule.Oid.FatebreakersImage"/>）直线投影（<see cref="SdkCloneProjectionSpec"/>），
/// 计算无危险直线的安全半场目标点，并同步处理 4 人火分摊 / 8 人雷分散。
/// </summary>
internal sealed class FruP1UtopianSkyComponent : EncounterComponent
{
    private static readonly Vector2 ArenaCenter = new(100f, 100f);

    private struct CloneLine
    {
        public ulong CloneId;
        public Vector2 OriginXZ;
        public float FacingRad;
        public float ResolveSec;
    }

    private readonly CloneLine[] _lines = new CloneLine[4];
    private int _lineCount;
    private byte _dangerousClockMask; // bits 0..7 表示 8 个时钟方位
    private int _mechanicKind; // 1=Stack, 2=Spread
    private float _resolveSec;

    /// <summary>构造 FRU P1 乌托邦天空组件。</summary>
    public FruP1UtopianSkyComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>已结算直线次数。</summary>
    public int NumLinesResolved { get; private set; }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_lines, 0, _lines.Length);
        _lineCount = 0;
        _dangerousClockMask = 0;
        _mechanicKind = 0;
        _resolveSec = 0f;
        NumLinesResolved = 0;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)FRUModule.Aid.UtopianSkyStack)
        {
            _mechanicKind = 1;
            _resolveSec = nowSec + 14.5f;
        }
        else if (cast.ActionId == (uint)FRUModule.Aid.UtopianSkySpread)
        {
            _mechanicKind = 2;
            _resolveSec = nowSec + 14.5f;
        }
        else if (cast.ActionId == (uint)FRUModule.Aid.BlastingZone)
        {
            AddCloneLine(caster.EntityId, caster.PosXZ, cast.RotationRad, cast.EndSec > nowSec ? cast.EndSec : nowSec + 10f);
        }
    }

    /// <inheritdoc />
    public override void OnActorModelStateChanged(in EncounterActor actor, ushort oldState, ushort newState, float nowSec)
    {
        if (actor.DataId == (uint)FRUModule.Oid.FatebreakersImage && newState == 4)
        {
            AddCloneLine(actor.EntityId, actor.PosXZ, actor.FacingRad, nowSec + 9.1f);
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)FRUModule.Aid.BlastingZoneAOE)
        {
            NumLinesResolved++;
            _lineCount = 0;
        }
        else if (cast.ActionId is (uint)FRUModule.Aid.SinboundFire or (uint)FRUModule.Aid.SinboundThunder)
        {
            _mechanicKind = 0;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _lineCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _lines[i].ResolveSec + 0.2f)
            {
                var rem = _lineCount - i - 1;
                if (rem > 0)
                    Array.Copy(_lines, i + 1, _lines, i, rem);
                _lines[--_lineCount] = default;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;
        var center = world.Arena.Shape != SdkArenaShape.Unbounded ? world.Arena.CenterXZ : ArenaCenter;

        for (var i = 0; i < _lineCount; i++)
        {
            ref readonly var l = ref _lines[i];
            sink.SubmitCloneProjection(new SdkCloneProjectionSpec
            {
                CloneEntityId = l.CloneId,
                SourceEntityId = l.CloneId,
                OriginXZ = l.OriginXZ,
                FacingRad = l.FacingRad,
                Shape = SdkHazardShape.Rect,
                Param1 = 50f,
                Param2 = 8f,
                ResolveAtSec = l.ResolveSec
            });

            sink.SubmitHazard(SdkHazardSpec.Rect(
                l.OriginXZ,
                l.FacingRad,
                50f,
                8f,
                nowSec,
                l.ResolveSec,
                id: (uint)(0x9CDD00 + i),
                dangerWeight: 4f));
        }

        // 若已识别 3 条危险方位，立即算出唯一安全半场轴向并引导玩家进入安全半场。
        if (_lineCount >= 3)
        {
            var folded = (byte)((_dangerousClockMask | (_dangerousClockMask >> 4)) & 0x0F);
            var safeAxis = 0;
            for (var k = 0; k < 4; k++)
            {
                if ((folded & (1 << k)) == 0)
                {
                    safeAxis = k;
                    break;
                }
            }

            var isGroup2 = world.PlayerSlot >= 4;
            var angle = (safeAxis * (MathF.PI * 0.25f)) + (isGroup2 ? MathF.PI : 0f);
            var dist = _mechanicKind == 1 ? 13f : 17.5f;
            var safeSpot = center + (SdkMath.DirectionFromFacing(angle) * dist);
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.PointAnchor,
                TargetXZ = safeSpot,
                RadiusYalms = 1.5f,
                Weight = 10f,
                StartSec = nowSec,
                EndSec = _resolveSec > nowSec ? _resolveSec : nowSec + 5f,
                DeadbandYalms = 0.35f,
                IsMandatory = true
            });
        }

        if (_mechanicKind != 0)
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = _mechanicKind == 1 ? (uint)FRUModule.Aid.SinboundFire : (uint)FRUModule.Aid.SinboundThunder,
                StatusId = _mechanicKind == 1 ? (uint)FRUModule.Aid.UtopianSkyStack : (uint)FRUModule.Aid.UtopianSkySpread,
                AffectedPartyMask = PartyBitMask.All8,
                RadiusYalms = _mechanicKind == 1 ? 6f : 5f,
                ResolveAtSec = _resolveSec > nowSec ? _resolveSec : nowSec + 6f,
                RequiresStack = _mechanicKind == 1,
                RequiresSpread = _mechanicKind == 2
            });
        }
    }

    private void AddCloneLine(ulong cloneId, Vector2 posXZ, float facingRad, float resolveSec)
    {
        if (_lineCount >= _lines.Length)
            return;

        _lines[_lineCount++] = new CloneLine
        {
            CloneId = cloneId,
            OriginXZ = posXZ,
            FacingRad = facingRad,
            ResolveSec = resolveSec
        };

        var off = posXZ - ArenaCenter;
        var ang = MathF.Atan2(off.X, off.Y);
        var idx = ((int)MathF.Round(ang / (MathF.PI * 0.25f)) + 8) & 7;
        _dangerousClockMask |= (byte)(1 << idx);
    }
}

/// <summary>
/// FRU P1 信念崩塌（Fall of Faith）4 轮火雷连线分摊分散队列组件：
/// 按顺序记录 4 轮火（分摊 90° 扇形）与雷（3 人分散 120° 扇形）连线至 <see cref="EncounterBlackboard"/> 序列通道，并提交分摊分散队列规约。
/// </summary>
internal sealed class FruP1FallOfFaithComponent : EncounterComponent
{
    /// <summary>黑板序列通道号（1=Fire 分摊, 2=Lightning 分散）。</summary>
    public const int SequenceLane = 0;

    private static readonly ulong KeyFofFireMask = SdkMath.Fnv1a64("fru_p1_fof_fire_mask");
    private static readonly Vector2 ArenaCenter = new(100f, 100f);

    private readonly ulong[] _tetherTargets = new ulong[4];
    private readonly bool[] _isFire = new bool[4];
    private int _tetherCount;
    private float _nextResolveSec;

    /// <summary>构造 FRU P1 信念崩塌组件。</summary>
    public FruP1FallOfFaithComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>已结算轮次（0..4）。</summary>
    public int NumResolved { get; private set; }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_tetherTargets, 0, _tetherTargets.Length);
        Array.Clear(_isFire, 0, _isFire.Length);
        _tetherCount = 0;
        _nextResolveSec = 0f;
        NumResolved = 0;
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId is not ((uint)FRUModule.TetherId.Fire or (uint)FRUModule.TetherId.Lightning))
            return;
        if (_tetherCount >= 4)
            return;

        var isFire = tether.TetherId == (uint)FRUModule.TetherId.Fire;
        _tetherTargets[_tetherCount] = tether.TargetEntityId;
        _isFire[_tetherCount] = isFire;
        _tetherCount++;
        if (_nextResolveSec <= nowSec)
            _nextResolveSec = nowSec + 4.1f;

        // 序列写入黑板（供全阶段日志与跨组件读取）。
        Blackboard.PushSequenceByte(SequenceLane, isFire ? (byte)1 : (byte)2);
        long fireBits = 0L;
        for (var i = 0; i < _tetherCount; i++)
        {
            if (_isFire[i])
                fireBits |= 1L << i;
        }
        Blackboard.SetInt64(KeyFofFireMask, fireBits);
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)FRUModule.Aid.FallOfFaithSinblaze or (uint)FRUModule.Aid.FallOfFaithSinsmite)
        {
            NumResolved++;
            _nextResolveSec = nowSec + 2.6f;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_tetherCount == 0 || NumResolved >= _tetherCount)
            return;

        var nowSec = world.NowSec;
        var center = world.Arena.Shape != SdkArenaShape.Unbounded ? world.Arena.CenterXZ : ArenaCenter;
        var round = NumResolved;
        var isFire = _isFire[round];
        var isEven = (round & 1) != 0;
        var sideSign = isEven ? 1f : -1f;
        var tetherSpot = center + new Vector2(sideSign * 5.5f, 0f);
        var resolveSec = _nextResolveSec > nowSec ? _nextResolveSec : nowSec + 3f;

        var roleOrder = Module.ActiveStrategy.RolePriorityOrder;
        var slots = default(SdkSlotBuffer8);
        slots[0] = new SdkSlotCandidate
        {
            SlotIndex = 0,
            AnchorXZ = tetherSpot,
            CoreRadiusYalms = 1.5f,
            PairGroupId = (byte)(round + 1),
            PreferredPosition = roleOrder[0],
            AllowedPositions = PartyPositionMask.All,
            IsVitalSlot = true,
            UptimeAffinity = SlotUptimeAffinity.MeleeMaxUptime
        };
        slots[1] = new SdkSlotCandidate
        {
            SlotIndex = 1,
            AnchorXZ = tetherSpot + new Vector2(sideSign * 2.5f, 0f),
            CoreRadiusYalms = 1.5f,
            PairGroupId = (byte)(round + 1),
            PreferredPosition = roleOrder[4],
            AllowedPositions = PartyPositionMask.All,
            IsVitalSlot = true,
            UptimeAffinity = SlotUptimeAffinity.MeleeMaxUptime
        };
        slots[2] = new SdkSlotCandidate
        {
            SlotIndex = 2,
            AnchorXZ = tetherSpot + new Vector2(0f, isFire ? 0f : -2.5f),
            CoreRadiusYalms = 1.5f,
            PairGroupId = (byte)(round + 1),
            PreferredPosition = roleOrder[7],
            AllowedPositions = PartyPositionMask.All,
            IsVitalSlot = true,
            UptimeAffinity = SlotUptimeAffinity.CasterLowMove
        };
        slots[3] = new SdkSlotCandidate
        {
            SlotIndex = 3,
            AnchorXZ = tetherSpot + new Vector2(0f, isFire ? 0f : 2.5f),
            CoreRadiusYalms = 1.5f,
            PairGroupId = (byte)(round + 1),
            PreferredPosition = roleOrder[6],
            AllowedPositions = PartyPositionMask.All,
            IsVitalSlot = true,
            UptimeAffinity = SlotUptimeAffinity.OuterBait
        };

        sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
        {
            RuleId = isFire ? (uint)FRUModule.Aid.FallOfFaithFire : (uint)FRUModule.Aid.FallOfFaithLightning,
            StageIndex = (byte)round,
            Mode = SdkSlotAssignmentMode.RoleBalancedPairStack,
            SlotCount = 4,
            Slots = slots,
            ResolveAtSec = resolveSec,
            AllowedPartyMask = PartyBitMask.All8
        });

        sink.SubmitDebuffWave(new SdkDebuffWaveSpec
        {
            WaveId = (uint)(0x9CC900 + round),
            StatusId = isFire ? (uint)FRUModule.TetherId.Fire : (uint)FRUModule.TetherId.Lightning,
            AffectedPartyMask = PartyBitMask.All8,
            TargetXZ = tetherSpot,
            RadiusYalms = 6f,
            ResolveAtSec = resolveSec,
            RequiresStack = isFire,
            RequiresSpread = !isFire
        });
    }
}

/// <summary>
/// FRU P2 钻石星尘（Diamond Dust）与镜中奇遇（Mirror, Mirror）综合组件：
/// 覆盖钢铁/月环、冰花与八方冰柱、天界击退（Knockback）+ 薄冰滑冰（ThinIce）+ 闪光护甲凝视（Gaze）+ 镜子延迟月环/扇形投影（<see cref="SdkCloneProjectionSpec"/>）。
/// </summary>
internal sealed class FruP2DiamondDustAndMirrorComponent : EncounterComponent
{
    private static readonly Vector2 ArenaCenter = new(100f, 100f);

    private bool _hasBlueMirror;
    private Vector2 _blueMirrorPosXZ;
    private float _blueMirrorEndSec;
    private bool _blueMirrorActive;

    private bool _thinIceActive;
    private float _thinIceStartSec;
    private float _thinIceEndSec;

    private bool _heavenlyStrikeActive;
    private float _heavenlyStrikeStartSec;
    private float _heavenlyStrikeEndSec;

    private bool _shiningArmorActive;
    private Vector2 _shiningArmorOriginXZ;
    private float _shiningArmorEndSec;

    private bool _twinActive;
    private Vector2 _twinOriginXZ;
    private float _twinFacingRad;
    private bool _twinFrontFirst;
    private float _twinEndSec;

    /// <summary>构造 FRU P2 钻石星尘与镜中奇遇组件。</summary>
    public FruP2DiamondDustAndMirrorComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _hasBlueMirror = false;
        _blueMirrorActive = false;
        _thinIceActive = false;
        _heavenlyStrikeActive = false;
        _shiningArmorActive = false;
        _twinActive = false;
    }

    /// <inheritdoc />
    public override void OnMapEffect(in MapEffectEvent mapEffect)
    {
        if (mapEffect.Index is >= 1 and <= 8 && mapEffect.State == 0x00020001u)
        {
            var deg = 225f - (mapEffect.Index * 45f);
            var rad = deg * (MathF.PI / 180f);
            _hasBlueMirror = true;
            _blueMirrorPosXZ = ArenaCenter + (SdkMath.DirectionFromFacing(rad) * 20f);
        }
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (actor.IsPlayer && status.StatusId == (uint)FRUModule.Sid.ThinIce)
        {
            _thinIceActive = true;
            _thinIceStartSec = nowSec;
            _thinIceEndSec = nowSec + MathF.Max(2f, status.RemainingSec);
        }
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (actor.IsPlayer && status.StatusId == (uint)FRUModule.Sid.ThinIce)
            _thinIceActive = false;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        var endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 5f;
        switch (cast.ActionId)
        {
            case (uint)FRUModule.Aid.ScytheKick:
                if (_hasBlueMirror)
                {
                    _blueMirrorActive = true;
                    _blueMirrorEndSec = endSec;
                }
                break;

            case (uint)FRUModule.Aid.HeavenlyStrike:
                _heavenlyStrikeActive = true;
                _heavenlyStrikeStartSec = nowSec;
                _heavenlyStrikeEndSec = endSec;
                break;

            case (uint)FRUModule.Aid.ShiningArmor:
                _shiningArmorActive = true;
                _shiningArmorOriginXZ = caster.PosXZ;
                _shiningArmorEndSec = endSec;
                break;

            case (uint)FRUModule.Aid.TwinStillnessFirst:
            case (uint)FRUModule.Aid.TwinSilenceFirst:
                _twinActive = true;
                _twinOriginXZ = caster.PosXZ;
                _twinFacingRad = cast.RotationRad;
                _twinFrontFirst = cast.ActionId == (uint)FRUModule.Aid.TwinStillnessFirst;
                _twinEndSec = endSec;
                break;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        switch (cast.ActionId)
        {
            case (uint)FRUModule.Aid.HeavenlyStrike:
                _heavenlyStrikeActive = false;
                break;
            case (uint)FRUModule.Aid.ShiningArmor:
                _shiningArmorActive = false;
                break;
            case (uint)FRUModule.Aid.ReflectedScytheKickBlue:
                _blueMirrorActive = false;
                break;
            case (uint)FRUModule.Aid.TwinStillnessSecond:
            case (uint)FRUModule.Aid.TwinSilenceSecond:
                _twinActive = false;
                break;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        var nowSec = world.NowSec;
        if (_blueMirrorActive && nowSec > _blueMirrorEndSec + 0.2f)
            _blueMirrorActive = false;
        if (_heavenlyStrikeActive && nowSec > _heavenlyStrikeEndSec + 0.2f)
            _heavenlyStrikeActive = false;
        if (_shiningArmorActive && nowSec > _shiningArmorEndSec + 0.2f)
            _shiningArmorActive = false;
        if (_twinActive && nowSec > _twinEndSec + 2.5f)
            _twinActive = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;
        var center = world.Arena.Shape != SdkArenaShape.Unbounded ? world.Arena.CenterXZ : ArenaCenter;

        if (_blueMirrorActive && _hasBlueMirror)
        {
            sink.SubmitCloneProjection(new SdkCloneProjectionSpec
            {
                CloneEntityId = (uint)FRUModule.Oid.FrozenMirror,
                OriginXZ = _blueMirrorPosXZ,
                Shape = SdkHazardShape.Donut,
                Param1 = 20f,
                Param2 = 4f,
                ResolveAtSec = _blueMirrorEndSec
            });

            sink.SubmitHazard(SdkHazardSpec.Donut(
                _blueMirrorPosXZ,
                4f,
                20f,
                nowSec,
                _blueMirrorEndSec,
                id: (uint)FRUModule.Aid.ReflectedScytheKickBlue,
                dangerWeight: 4f));
        }

        if (_heavenlyStrikeActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Knockback,
                OriginXZ = center,
                DistanceYalms = 12f,
                StartSec = _heavenlyStrikeStartSec,
                EndSec = _heavenlyStrikeEndSec,
                IsRadial = true,
                ImmuneCanNegate = true,
                TargetPartyMask = PartyBitMask.All8
            });
        }

        if (_thinIceActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.ThinIce,
                OriginXZ = world.Player.PosXZ,
                DistanceYalms = 10f,
                StartSec = _thinIceStartSec,
                EndSec = _thinIceEndSec,
                TargetPartyMask = world.PlayerSlot >= 0 ? PartyBitMask.FromSlot(world.PlayerSlot) : PartyBitMask.All8
            });
        }

        if (_shiningArmorActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Gaze,
                OriginXZ = _shiningArmorOriginXZ,
                StartSec = nowSec,
                EndSec = _shiningArmorEndSec,
                TargetPartyMask = PartyBitMask.All8
            });
        }

        if (_twinActive)
        {
            var facing = _twinFrontFirst ? _twinFacingRad : SdkMath.NormalizeSignedAngle(_twinFacingRad + MathF.PI);
            var halfAngle = _twinFrontFirst ? (135f * (MathF.PI / 180f)) : (45f * (MathF.PI / 180f));
            sink.SubmitHazard(SdkHazardSpec.Cone(
                _twinOriginXZ,
                facing,
                40f,
                halfAngle,
                nowSec,
                _twinEndSec,
                id: (uint)FRUModule.Aid.TwinStillnessFirst,
                dangerWeight: 4f));
        }
    }
}

/// <summary>
/// FRU P2 光之暴走（Light Rampant）锁链防交叉组件：
/// 追踪 6 人光链（<see cref="FRUModule.TetherId.LightRampantChains"/> / <see cref="FRUModule.TetherId.LightRampantCurse"/>）与 2 人流光锤，
/// 提交 <see cref="SdkSlotAssignmentMode.TopologyUncrossing"/> 拓扑防交叉槽位分配与 <see cref="SdkCoupledBandSpec"/> 最小链长 <c>&gt;= 8y</c> 约束。
/// </summary>
internal sealed class FruP2LightRampantComponent : EncounterComponent
{
    /// <summary>光之暴走锁链最小安全长度（雅尔姆）。</summary>
    public const float MinChainLengthYalms = 8f;

    private static readonly Vector2 ArenaCenter = new(100f, 100f);

    private struct ChainLink
    {
        public ulong SourceId;
        public ulong TargetId;
        public float StartSec;
    }

    private readonly ChainLink[] _links = new ChainLink[8];
    private int _linkCount;
    private PartyBitMask _puddleBaiters;
    private bool _active;
    private float _resolveSec;

    /// <summary>构造 FRU P2 光之暴走组件。</summary>
    public FruP2LightRampantComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>当前活跃光链数。</summary>
    public int ActiveChainCount => _linkCount;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_links, 0, _links.Length);
        _linkCount = 0;
        _puddleBaiters = PartyBitMask.Empty;
        _active = false;
        _resolveSec = 0f;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)FRUModule.Aid.LightRampant)
        {
            _active = true;
            _resolveSec = nowSec + 15f;
        }
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (iconId == (uint)FRUModule.IconId.LuminousHammer)
        {
            _active = true;
            var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
            if ((uint)slot < 8u)
                _puddleBaiters = _puddleBaiters.With(slot);
        }
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId is not ((uint)FRUModule.TetherId.LightRampantChains or (uint)FRUModule.TetherId.LightRampantCurse))
            return;

        _active = true;
        if (_resolveSec <= nowSec)
            _resolveSec = nowSec + 10.3f;

        for (var i = 0; i < _linkCount; i++)
        {
            if (_links[i].SourceId == source.EntityId)
            {
                _links[i].TargetId = tether.TargetEntityId;
                _links[i].StartSec = nowSec;
                return;
            }
        }

        if (_linkCount < _links.Length)
        {
            _links[_linkCount++] = new ChainLink
            {
                SourceId = source.EntityId,
                TargetId = tether.TargetEntityId,
                StartSec = nowSec
            };
        }
    }

    /// <inheritdoc />
    public override void OnUntethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId != 0u
            && tether.TetherId != (uint)FRUModule.TetherId.LightRampantChains
            && tether.TetherId != (uint)FRUModule.TetherId.LightRampantCurse)
        {
            return;
        }

        for (var i = _linkCount - 1; i >= 0; i--)
        {
            if (_links[i].SourceId == source.EntityId)
            {
                var rem = _linkCount - i - 1;
                if (rem > 0)
                    Array.Copy(_links, i + 1, _links, i, rem);
                _links[--_linkCount] = default;
            }
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)FRUModule.Aid.BrightHunger)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active && _linkCount == 0)
            return;

        var nowSec = world.NowSec;
        var center = world.Arena.Shape != SdkArenaShape.Unbounded ? world.Arena.CenterXZ : ArenaCenter;
        var resolveSec = _resolveSec > nowSec ? _resolveSec : nowSec + 6f;

        // 1. 按攻略选项 p2.light_rampant（MoogleSwap / Game8Box / NaPf）构建 6 座光塔槽位与 TopologyUncrossing 求解规约。
        var strategy = Module.ActiveStrategy;
        var isGame8Box = strategy.IsOption(FRUModule.OptP2LightRampant, "Game8Box");
        var isNaPf = strategy.IsOption(FRUModule.OptP2LightRampant, "NaPf");

        var slots = default(SdkSlotBuffer8);
        var selfPos = world.GetPartyPosition(world.PlayerSlot);
        if (selfPos == PartyPosition.None)
            selfPos = world.Player.PartyPosition;
        var selfAssignedSlot = -1;

        for (var i = 0; i < 6; i++)
        {
            float deg;
            float radius;
            PartyPosition preferred;
            SlotUptimeAffinity affinity;

            if (isGame8Box)
            {
                // Game8 方框构型：近战塔更贴近 Boss（12.5y），法系中距（15y），远敏外围（17.5y）。
                deg = 270f - (i * 60f);
                preferred = i switch
                {
                    0 => PartyPosition.MT,
                    1 => PartyPosition.D1,
                    2 => PartyPosition.D2,
                    3 => PartyPosition.ST,
                    4 => PartyPosition.D4,
                    _ => PartyPosition.D3
                };
                radius = preferred is PartyPosition.MT or PartyPosition.ST or PartyPosition.D1 or PartyPosition.D2
                    ? 12.5f
                    : (preferred == PartyPosition.D4 ? 15.0f : 17.5f);
            }
            else if (isNaPf)
            {
                // NA-PF 逆时针双蝴蝶结构型：北半场职能 + 南半场 DPS。
                deg = 120f + (i * 60f);
                preferred = i switch
                {
                    0 => PartyPosition.MT,
                    1 => PartyPosition.H1,
                    2 => PartyPosition.ST,
                    3 => PartyPosition.D1,
                    4 => PartyPosition.D3,
                    _ => PartyPosition.D2
                };
                radius = preferred is PartyPosition.MT or PartyPosition.ST or PartyPosition.D1 or PartyPosition.D2
                    ? 14.0f
                    : 16.5f;
            }
            else
            {
                // CN-Moogle 默认正六边形构型（兼容既有测试）。
                deg = 240f - (i * 60f);
                preferred = i switch
                {
                    0 => PartyPosition.MT,
                    1 => PartyPosition.ST,
                    2 => PartyPosition.D1,
                    3 => PartyPosition.D2,
                    4 => PartyPosition.D4,
                    _ => PartyPosition.D3
                };
                radius = 16.0f;
            }

            affinity = preferred is PartyPosition.MT or PartyPosition.ST or PartyPosition.D1 or PartyPosition.D2
                ? SlotUptimeAffinity.MeleeMaxUptime
                : (preferred == PartyPosition.D3 ? SlotUptimeAffinity.OuterBait : SlotUptimeAffinity.CasterLowMove);

            var rad = deg * (MathF.PI / 180f);
            var pos = center + (SdkMath.DirectionFromFacing(rad) * radius);
            slots[i] = new SdkSlotCandidate
            {
                SlotIndex = (byte)i,
                AnchorXZ = pos,
                CoreRadiusYalms = 4f,
                PairGroupId = (byte)(i / 3),
                PreferredPosition = preferred,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true,
                UptimeAffinity = affinity
            };

            if (selfPos == preferred)
                selfAssignedSlot = i;
        }

        sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
        {
            RuleId = (uint)FRUModule.Aid.LightRampant,
            StageIndex = 0,
            Mode = SdkSlotAssignmentMode.TopologyUncrossing,
            SlotCount = 6,
            Slots = slots,
            ResolveAtSec = resolveSec,
            AllowedPartyMask = PartyBitMask.All8 & ~_puddleBaiters
        });

        // 2. 光链连线渲染与双边最小链长 >= 8y 距离带约束。
        var selfId = world.Player.EntityId;
        var selfHasChain = false;
        for (var i = 0; i < _linkCount; i++)
        {
            ref readonly var link = ref _links[i];
            if (!world.TryFindActor(link.SourceId, out var src) || !world.TryFindActor(link.TargetId, out var dst))
                continue;

            sink.SubmitRadarMarker(new SdkRadarMarkerSpec
            {
                Id = (uint)(0x9D1400 + i),
                Kind = SdkRadarMarkerKind.LineLink,
                PosXZ = src.PosXZ,
                SecondaryXZ = dst.PosXZ,
                Label = "LR-CHAIN",
                ExpiresAtSec = resolveSec + 0.5f
            });

            if (selfId == link.SourceId || selfId == link.TargetId)
            {
                selfHasChain = true;
                var partner = selfId == link.SourceId ? dst : src;
                sink.SubmitCoupledBand(new SdkCoupledBandSpec
                {
                    RuleId = (uint)(0x9D1420 + i),
                    Kind = SdkCoupledBandKind.PairDistanceBand,
                    PartnerEntityId = partner.EntityId,
                    AnchorXZ = partner.PosXZ,
                    MinDistanceYalms = MinChainLengthYalms,
                    MaxDistanceYalms = 0f,
                    StartSec = link.StartSec,
                    EndSec = resolveSec,
                    Weight = 11f
                });
                sink.SubmitGoal(new SdkGoalSpec
                {
                    Kind = SdkGoalKind.StayOutside,
                    TargetXZ = partner.PosXZ,
                    TargetEntityId = partner.EntityId,
                    RadiusYalms = MinChainLengthYalms,
                    Weight = 11f,
                    StartSec = MathF.Max(nowSec, resolveSec - 0.5f),
                    EndSec = resolveSec,
                    IsMandatory = true
                });
            }
        }

        if (!selfHasChain && selfAssignedSlot >= 0)
        {
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.SoakDisk,
                TargetXZ = slots[selfAssignedSlot].AnchorXZ,
                RadiusYalms = 2.0f,
                Weight = 10f,
                StartSec = nowSec,
                EndSec = resolveSec,
                DeadbandYalms = 0.25f,
                IsMandatory = true
            });
        }
    }
}
