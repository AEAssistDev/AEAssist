using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// DSW2 跨阶段灭杀誓言追踪器（<see cref="KeepOnPhaseChange"/> 为 true）：
/// 追踪 P6 灭杀誓言（MortalVow）持有者、传递进度与灭杀赎罪（MortalAtonement）掩码并持久化写入黑板，
/// 在 P6 发射交接目标/非交接避让，并在 P6 → P7 转阶段后持续保留黑板历史与雷达标注。
/// </summary>
internal sealed class Dsw2MortalVowTracker : EncounterComponent
{
    private ulong _holderEntityId;
    private float _holderExpireSec;
    private int _progress;
    private PartyBitMask _atonementMask;

    /// <summary>构造灭杀誓言跨阶段追踪器。</summary>
    public Dsw2MortalVowTracker(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override bool KeepOnPhaseChange => true;

    /// <inheritdoc />
    public override void Reset()
    {
        _holderEntityId = 0UL;
        _holderExpireSec = 0f;
        _progress = 0;
        _atonementMask = PartyBitMask.Empty;
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == (uint)DSW2Module.Sid.MortalVow)
        {
            _holderEntityId = actor.EntityId;
            _holderExpireSec = nowSec + MathF.Max(10f, status.RemainingSec);
            Blackboard.SetEntityId(DSW2Module.MortalVowHolderKey, _holderEntityId);
            Blackboard.UpsertSpatialByEntity(
                DSW2Module.MortalVowTag,
                actor.EntityId,
                actor.DataId,
                actor.PosXZ,
                actor.FacingRad,
                Module.CurrentPhaseId,
                nowSec,
                flags: (uint)_progress,
                exposeToRadar: true,
                radarLabel: "VOW");
        }
        else if (status.StatusId == (uint)DSW2Module.Sid.MortalAtonement)
        {
            var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
            if ((uint)slot < 8u)
            {
                _atonementMask = _atonementMask.With(slot);
                Blackboard.SetBitMask(DSW2Module.MortalAtonementMaskKey, _atonementMask);
            }
        }
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == (uint)DSW2Module.Sid.MortalVow && actor.EntityId == _holderEntityId)
        {
            _holderEntityId = 0UL;
            _holderExpireSec = 0f;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)DSW2Module.Aid.MortalVowApply or (uint)DSW2Module.Aid.MortalVowPass)
        {
            _progress++;
            Blackboard.SetInt64(DSW2Module.MortalVowProgressKey, _progress);
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_holderEntityId != 0UL && world.TryFindActor(_holderEntityId, out var holder))
        {
            Blackboard.UpsertSpatialByEntity(
                DSW2Module.MortalVowTag,
                holder.EntityId,
                holder.DataId,
                holder.PosXZ,
                holder.FacingRad,
                world.PhaseId,
                world.NowSec,
                flags: (uint)_progress,
                exposeToRadar: true,
                radarLabel: "VOW");
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        // 灭杀誓言交接仅在 P6 双龙阶段执行；进入 P7 后仍由 KeepOnPhaseChange 完整保留黑板记录与雷达标注，不再干扰 P7 走位。
        if (!string.Equals(world.PhaseId, "P6_DoubleDragons", StringComparison.Ordinal))
            return;

        if (_holderEntityId == 0UL || world.NowSec > _holderExpireSec || !world.TryFindActor(_holderEntityId, out var holder))
            return;

        // 仅在临近传递（最后 6 秒）输出交接/避让信号
        var remaining = _holderExpireSec - world.NowSec;
        if (remaining > 6.0f)
            return;

        var expectedTargetPos = _progress switch
        {
            1 => PartyPosition.MT,
            2 => PartyPosition.ST,
            3 => PartyPosition.D1,
            _ => PartyPosition.D3
        };

        var selfPos = world.GetPartyPosition(world.PlayerSlot);
        if (selfPos == PartyPosition.None)
            selfPos = world.Player.PartyPosition;

        var isSelfHolder = _holderEntityId == world.Player.EntityId;
        var isSelfReceiver = selfPos == expectedTargetPos && !isSelfHolder;

        if (isSelfReceiver)
        {
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.StackOnAlly,
                TargetXZ = holder.PosXZ,
                RadiusYalms = 4.0f,
                TargetEntityId = _holderEntityId,
                Weight = 13.0f,
                StartSec = world.NowSec,
                EndSec = _holderExpireSec,
                IsMandatory = true
            });
        }
        else if (!isSelfHolder)
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(holder.PosXZ, 5.5f, world.NowSec, _holderExpireSec, SdkHazardCertainty.AllyOwnedDynamic, _holderEntityId, 279530u, dangerWeight: 4.0f));
        }

        sink.SubmitDebuffWave(new SdkDebuffWaveSpec
        {
            WaveId = 279531u,
            StatusId = (uint)DSW2Module.Sid.MortalVow,
            AffectedPartyMask = _atonementMask,
            TargetXZ = holder.PosXZ,
            RadiusYalms = 5.0f,
            ResolveAtSec = _holderExpireSec,
            RequiresStack = isSelfHolder || isSelfReceiver,
            RequiresSpread = !isSelfHolder && !isSelfReceiver
        });
    }
}

/// <summary>
/// DSW2 P2/P5 邪龙双凝视（DragonsGaze：外场眼 + 骑神本体双源背对）组件。
/// </summary>
internal sealed class Dsw2DragonsGazeComponent : EncounterComponent
{
    private bool _active;
    private Vector2 _outerEyePos;
    private Vector2 _bossEyePos;
    private float _startSec;
    private float _endSec;

    /// <summary>构造邪龙凝视组件。</summary>
    public Dsw2DragonsGazeComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset() => _active = false;

    /// <inheritdoc />
    public override void OnMapEffect(in MapEffectEvent mapEffect)
    {
        if (mapEffect.Index <= 7 && mapEffect.State == 0x00020001u)
        {
            var angleRad = (180f - (mapEffect.Index * 45f)) * (MathF.PI / 180f);
            _outerEyePos = DSW2Module.ArenaCenterXZ + (SdkMath.DirectionFromFacing(angleRad) * 40f);
            _bossEyePos = DSW2Module.ArenaCenterXZ;
            _active = true;
            _startSec = mapEffect.ObservedAtSec;
            _endSec = mapEffect.ObservedAtSec + 6.0f;
        }
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)DSW2Module.Aid.DragonsGaze)
        {
            _active = true;
            _bossEyePos = caster.PosXZ;
            if (_outerEyePos.LengthSquared() < 1f)
                _outerEyePos = DSW2Module.ArenaCenterXZ + new Vector2(0f, -40f);
            _startSec = nowSec;
            _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4.0f;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)DSW2Module.Aid.DragonsGazeAOE)
            _active = false;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_active && world.NowSec > _endSec + 0.25f)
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
            OriginXZ = _outerEyePos,
            StartSec = _startSec,
            EndSec = _endSec,
            TargetPartyMask = PartyBitMask.All8
        });

        sink.SubmitKinematicsOverride(new SdkKinematicsSpec
        {
            Kind = SdkKinematicsKind.Gaze,
            OriginXZ = _bossEyePos,
            StartSec = _startSec,
            EndSec = _endSec,
            TargetPartyMask = PartyBitMask.All8
        });
    }
}

/// <summary>
/// P2 骑神大挥击（BroadSwing 3 连 120° 旋转扇形）组件。
/// </summary>
internal sealed class Dsw2BroadSwingComponent : EncounterComponent
{
    private bool _active;
    private Vector2 _originXZ;
    private float _baseFacing;
    private float _stepRad;
    private float _firstHitSec;
    private int _castsLeft;

    /// <summary>构造大挥击组件。</summary>
    public Dsw2BroadSwingComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _active = false;
        _castsLeft = 0;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)DSW2Module.Aid.BroadSwingRL or (uint)DSW2Module.Aid.BroadSwingLR)
        {
            _active = true;
            _originXZ = caster.PosXZ;
            var rightFirst = cast.ActionId == (uint)DSW2Module.Aid.BroadSwingRL;
            _baseFacing = SdkMath.NormalizeSignedAngle(cast.RotationRad + (rightFirst ? -MathF.PI * 0.5f : MathF.PI * 0.5f));
            _stepRad = rightFirst ? MathF.PI * 0.5f : -MathF.PI * 0.5f;
            _firstHitSec = cast.EndSec > nowSec ? cast.EndSec + 0.8f : nowSec + 3.8f;
            _castsLeft = 3;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (_active && cast.ActionId == (uint)DSW2Module.Aid.BroadSwingAOE)
        {
            _castsLeft--;
            _baseFacing = SdkMath.NormalizeSignedAngle(_baseFacing + _stepRad);
            _firstHitSec = nowSec + 1.0f;
            if (_castsLeft <= 0)
                _active = false;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active || _castsLeft <= 0)
            return;

        sink.SubmitHazard(SdkHazardSpec.Cone(_originXZ, _baseFacing, 40f, MathF.PI / 3f, world.NowSec, _firstHitSec, id: 255380u, dangerWeight: 4.5f));
    }
}

/// <summary>
/// P2 圣杖陨石（Sanctity of the Ward / Prey）策略化 8 人槽位组件：
/// 读取 <c>p2.sanctity_meteor</c>（<c>Standard_Clockwise</c> / <c>Game8_FixedRole</c> / <c>NaPf_CounterClockwise</c>）与 <see cref="EncounterWorldView.GetPartyPosition"/>，
/// 输出带 <see cref="SlotUptimeAffinity"/> 的 8 人陨石/踩塔站位槽位，零堆分配。
/// </summary>
internal sealed class Dsw2P2SanctityMeteorComponent : EncounterComponent
{
    private bool _active;
    private float _endSec;
    private PartyBitMask _preyMask;

    /// <summary>构造 P2 圣杖陨石策略组件。</summary>
    public Dsw2P2SanctityMeteorComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _active = false;
        _endSec = 0f;
        _preyMask = PartyBitMask.Empty;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)DSW2Module.Aid.SanctityofTheWard)
        {
            _active = true;
            _endSec = nowSec + 18.0f;
        }
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (iconId == (uint)DSW2Module.IconId.Prey)
        {
            _active = true;
            _endSec = nowSec + 12.0f;
            var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
            if ((uint)slot < 8u)
                _preyMask = _preyMask.With(slot);
        }
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == (uint)DSW2Module.Sid.Prey)
        {
            _active = true;
            _endSec = nowSec + MathF.Max(8.0f, status.RemainingSec);
            var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
            if ((uint)slot < 8u)
                _preyMask = _preyMask.With(slot);
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_active && world.NowSec > _endSec + 0.2f)
            Reset();
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        var strategy = Module.ActiveStrategy;
        var isGame8 = strategy.IsOption(DSW2Module.OptP2SanctityMeteor, "Game8_FixedRole");
        var isCcw = strategy.IsOption(DSW2Module.OptP2SanctityMeteor, "NaPf_CounterClockwise");
        var roleOrder = strategy.RolePriorityOrder;
        var cwSign = isCcw ? -1f : 1f;
        var basePhaseOffset = isGame8 ? 0f : (MathF.PI * 0.25f * cwSign);

        var slots = default(SdkSlotBuffer8);
        for (var i = 0; i < 8; i++)
        {
            var pref = roleOrder[i];
            var isMeleeOrTank = pref is PartyPosition.MT or PartyPosition.ST or PartyPosition.D1 or PartyPosition.D2;
            var angle = basePhaseOffset + (i * (MathF.PI * 0.25f) * cwSign);
            var radius = isMeleeOrTank ? 11.5f : (pref == PartyPosition.D3 ? 17.0f : 14.5f);
            var affinity = isMeleeOrTank
                ? SlotUptimeAffinity.MeleeMaxUptime
                : (pref == PartyPosition.D3 ? SlotUptimeAffinity.OuterBait : SlotUptimeAffinity.CasterLowMove);

            slots[i] = new SdkSlotCandidate
            {
                SlotIndex = (byte)i,
                AnchorXZ = DSW2Module.ArenaCenterXZ + (SdkMath.DirectionFromFacing(angle) * radius),
                CoreRadiusYalms = 2.0f,
                PairGroupId = (byte)(i & 3),
                PreferredPosition = pref,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true,
                UptimeAffinity = affinity
            };
        }

        sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
        {
            RuleId = (uint)DSW2Module.Aid.SanctityofTheWard,
            StageIndex = 0,
            Mode = SdkSlotAssignmentMode.PriorityQueue,
            SlotCount = 8,
            Slots = slots,
            ResolveAtSec = _endSec,
            AllowedPartyMask = PartyBitMask.All8
        });
    }
}

/// <summary>
/// P3 尼德霍格先钢后月 / 先月后钢（Gnash and Lash）两段连招组件。
/// </summary>
internal sealed class Dsw2P3GnashLashComponent : EncounterComponent
{
    private bool _active;
    private bool _firstIsCircle;
    private int _remaining;
    private Vector2 _originXZ;
    private float _firstHitSec;

    /// <summary>构造先钢后月组件。</summary>
    public Dsw2P3GnashLashComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _active = false;
        _remaining = 0;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)DSW2Module.Aid.GnashAndLash or (uint)DSW2Module.Aid.LashAndGnash)
        {
            _active = true;
            _firstIsCircle = cast.ActionId == (uint)DSW2Module.Aid.GnashAndLash;
            _remaining = 2;
            _originXZ = caster.PosXZ;
            _firstHitSec = nowSec + 3.7f;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (_active && cast.ActionId is (uint)DSW2Module.Aid.GnashingWheel or (uint)DSW2Module.Aid.LashingWheel)
        {
            _remaining--;
            _firstIsCircle = !_firstIsCircle;
            _firstHitSec = nowSec + 3.1f;
            if (_remaining <= 0)
                _active = false;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active || _remaining <= 0)
            return;

        if (_firstIsCircle)
            sink.SubmitHazard(SdkHazardSpec.Circle(_originXZ, 8.0f, world.NowSec, _firstHitSec, id: 263890u, dangerWeight: 4.0f));
        else
            sink.SubmitHazard(SdkHazardSpec.Donut(_originXZ, 8.0f, 40.0f, world.NowSec, _firstHitSec, id: 263900u, dangerWeight: 4.0f));
    }
}

/// <summary>
/// P3 尼德霍格麻将踩塔（Dive from Grace 1–3 号箭头跳与暗黑龙踩塔）组件。
/// </summary>
internal sealed class Dsw2P3DiveFromGraceComponent : EncounterComponent
{
    private readonly int[] _orderBySlot = new int[8];
    private readonly int[] _dirBySlot = new int[8]; // -1 后跳, 0 原地, +1 前跳
    private readonly Vector2[] _towers = new Vector2[4];
    private readonly float[] _towerEndSec = new float[4];
    private int _towerCount;
    private bool _active;

    /// <summary>构造 P3 堕天龙炎冲麻将踩塔组件。</summary>
    public Dsw2P3DiveFromGraceComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_orderBySlot, 0, 8);
        Array.Clear(_dirBySlot, 0, 8);
        _towerCount = 0;
        _active = false;
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
        if ((uint)slot >= 8u)
            return;

        switch (status.StatusId)
        {
            case (uint)DSW2Module.Sid.Jump1: _orderBySlot[slot] = 1; _active = true; break;
            case (uint)DSW2Module.Sid.Jump2: _orderBySlot[slot] = 2; _active = true; break;
            case (uint)DSW2Module.Sid.Jump3: _orderBySlot[slot] = 3; _active = true; break;
            case (uint)DSW2Module.Sid.JumpCenter: _dirBySlot[slot] = 0; break;
            case (uint)DSW2Module.Sid.JumpForward: _dirBySlot[slot] = 1; break;
            case (uint)DSW2Module.Sid.JumpBackward: _dirBySlot[slot] = -1; break;
        }
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)DSW2Module.Aid.DarkdragonDive
            or (uint)DSW2Module.Aid.DarkdragonDive1
            or (uint)DSW2Module.Aid.DarkdragonDive2
            or (uint)DSW2Module.Aid.DarkdragonDive3
            or (uint)DSW2Module.Aid.DarkdragonDive4)
        {
            if (_towerCount < _towers.Length)
            {
                _towers[_towerCount] = caster.PosXZ;
                _towerEndSec[_towerCount] = cast.EndSec > nowSec ? cast.EndSec : nowSec + 2.5f;
                _towerCount++;
            }
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _towerCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _towerEndSec[i] + 0.15f)
            {
                var rem = _towerCount - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_towers, i + 1, _towers, i, rem);
                    Array.Copy(_towerEndSec, i + 1, _towerEndSec, i, rem);
                }
                _towerCount--;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active && _towerCount == 0)
            return;

        if (_towerCount > 0)
        {
            var strategy = Module.ActiveStrategy;
            var useGame8Order = strategy.IsOption(DSW2Module.OptP3NidhoggTowerPriority, "H1MTSTD1D2D3D4H2");
            var roleOrder = strategy.RolePriorityOrder;
            var cwSign = strategy.PreferClockwise ? 1f : -1f;
            var bossPos = world.HasPrimaryBoss ? world.PrimaryBoss.PosXZ : DSW2Module.ArenaCenterXZ;

            Span<int> sorted = stackalloc int[4];
            Span<float> angles = stackalloc float[4];
            for (var i = 0; i < _towerCount; i++)
            {
                sorted[i] = i;
                var off = _towers[i] - DSW2Module.ArenaCenterXZ;
                var ang = MathF.Atan2(off.X, -off.Y) * cwSign;
                if (ang < 0f)
                    ang += MathF.PI * 2f;
                angles[i] = ang;
            }

            for (var i = 1; i < _towerCount; i++)
            {
                var ki = sorted[i];
                var ka = angles[i];
                var j = i - 1;
                while (j >= 0 && angles[j] > ka)
                {
                    sorted[j + 1] = sorted[j];
                    angles[j + 1] = angles[j];
                    j--;
                }
                sorted[j + 1] = ki;
                angles[j + 1] = ka;
            }

            var closestIdx = 0;
            var farthestIdx = 0;
            var closestDistSq = float.MaxValue;
            var farthestDistSq = -1f;
            for (var i = 0; i < _towerCount; i++)
            {
                var dSq = Vector2.DistanceSquared(_towers[sorted[i]], bossPos);
                if (dSq < closestDistSq)
                {
                    closestDistSq = dSq;
                    closestIdx = i;
                }
                if (dSq > farthestDistSq)
                {
                    farthestDistSq = dSq;
                    farthestIdx = i;
                }
            }

            var slots = default(SdkSlotBuffer8);
            for (var i = 0; i < _towerCount; i++)
            {
                var towerPos = _towers[sorted[i]];
                var pref = useGame8Order
                    ? (i switch
                    {
                        0 => PartyPosition.H1,
                        1 => PartyPosition.MT,
                        2 => PartyPosition.ST,
                        _ => PartyPosition.D1
                    })
                    : roleOrder[i % roleOrder.Length];
                var affinity = i == closestIdx
                    ? SlotUptimeAffinity.MeleeMaxUptime
                    : (i == farthestIdx && _towerCount >= 3 ? SlotUptimeAffinity.OuterBait : SlotUptimeAffinity.CasterLowMove);
                slots[i] = new SdkSlotCandidate
                {
                    SlotIndex = (byte)i,
                    AnchorXZ = towerPos,
                    CoreRadiusYalms = 5.0f,
                    PreferredPosition = pref,
                    AllowedPositions = PartyPositionMask.All,
                    IsVitalSlot = true,
                    UptimeAffinity = affinity
                };
            }

            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = (uint)DSW2Module.Aid.DarkdragonDive,
                Mode = SdkSlotAssignmentMode.PriorityQueue,
                SlotCount = (byte)_towerCount,
                Slots = slots,
                ResolveAtSec = _towerEndSec[0],
                AllowedPartyMask = PartyBitMask.All8
            });
        }
    }
}

/// <summary>
/// P4 邪眼（Hatebound 红蓝连线撞球与幻象冲换色）组件。
/// </summary>
internal sealed class Dsw2P4HateboundComponent : EncounterComponent
{
    private PartyBitMask _redMask;
    private PartyBitMask _blueMask;

    /// <summary>构造 P4 邪眼组件。</summary>
    public Dsw2P4HateboundComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _redMask = PartyBitMask.Empty;
        _blueMask = PartyBitMask.Empty;
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
        if ((uint)slot >= 8u)
            return;

        if (status.StatusId == (uint)DSW2Module.Sid.Clawbound)
            _redMask = _redMask.With(slot);
        else if (status.StatusId == (uint)DSW2Module.Sid.Fangbound)
            _blueMask = _blueMask.With(slot);
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
        if ((uint)slot >= 8u)
            return;

        if (status.StatusId == (uint)DSW2Module.Sid.Clawbound)
            _redMask = _redMask.Without(slot);
        else if (status.StatusId == (uint)DSW2Module.Sid.Fangbound)
            _blueMask = _blueMask.Without(slot);
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var selfSlot = world.PlayerSlot >= 0 ? world.PlayerSlot : 0;
        var isRed = _redMask.Has(selfSlot);

        for (var i = 0; i < world.Actors.Length; i++)
        {
            var a = world.Actors[i];
            if (a.IsDead || (a.DataId != (uint)DSW2Module.Oid.AzurePrice && a.DataId != (uint)DSW2Module.Oid.GildedPrice))
                continue;

            var isYellowOrb = a.DataId == (uint)DSW2Module.Oid.GildedPrice;
            if (isRed == isYellowOrb)
            {
                sink.SubmitGoal(new SdkGoalSpec
                {
                    Kind = SdkGoalKind.SoakDisk,
                    TargetXZ = a.PosXZ,
                    RadiusYalms = 3.0f,
                    Weight = 9.0f,
                    StartSec = world.NowSec,
                    EndSec = world.NowSec + 5.0f,
                    IsMandatory = false
                });
            }
            else
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(a.PosXZ, 6.0f, world.NowSec, world.NowSec + 5.0f, ownerEntityId: a.EntityId, id: 268150u + (uint)i));
            }
        }
    }
}

/// <summary>
/// P5 至天之阵（Death of the Heavens）死宣踩白圈与 PlayStation 四对锁链组件。
/// </summary>
internal sealed class Dsw2P5DeathOfTheHeavensComponent : EncounterComponent
{
    private readonly Vector2[] _cleanses = new Vector2[4];
    private int _cleanseCount;
    private PartyBitMask _doomMask;
    private float _resolveSec;

    /// <summary>构造至天之阵组件。</summary>
    public Dsw2P5DeathOfTheHeavensComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _cleanseCount = 0;
        _doomMask = PartyBitMask.Empty;
        _resolveSec = 0f;
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == (uint)DSW2Module.Sid.Doom)
        {
            var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
            if ((uint)slot < 8u)
            {
                _doomMask = _doomMask.With(slot);
                _resolveSec = nowSec + MathF.Max(8f, status.RemainingSec);
            }
        }
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == (uint)DSW2Module.Sid.Doom)
        {
            var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
            if ((uint)slot < 8u)
                _doomMask = _doomMask.Without(slot);
        }
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId == (uint)DSW2Module.Oid.VoidzoneCleanse && _cleanseCount < _cleanses.Length)
            _cleanses[_cleanseCount++] = actor.PosXZ;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_cleanseCount == 0)
            return;

        var selfSlot = world.PlayerSlot >= 0 ? world.PlayerSlot : 0;
        var hasDoom = _doomMask.Has(selfSlot);

        if (hasDoom)
        {
            var bestIdx = 0;
            var bestDistSq = float.MaxValue;
            for (var i = 0; i < _cleanseCount; i++)
            {
                var dSq = Vector2.DistanceSquared(world.Player.PosXZ, _cleanses[i]);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestIdx = i;
                }
            }

            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.SoakDisk,
                TargetXZ = _cleanses[bestIdx],
                RadiusYalms = 1.5f,
                Weight = 15.0f,
                StartSec = world.NowSec,
                EndSec = _resolveSec > world.NowSec ? _resolveSec : world.NowSec + 8.0f,
                IsMandatory = true
            });
        }
        else
        {
            for (var i = 0; i < _cleanseCount; i++)
                sink.SubmitHazard(SdkHazardSpec.Circle(_cleanses[i], 1.5f, world.NowSec, world.NowSec + 6.0f, id: 275420u + (uint)i));
        }
    }
}

/// <summary>
/// P6 双龙圣翼半场与扩散/纠缠之炎组件。
/// </summary>
internal sealed class Dsw2P6HallowedAndFlamesComponent : EncounterComponent
{
    private bool _wingsActive;
    private Vector2 _wingsOrigin;
    private float _wingsFacing;
    private float _wingsEndSec;
    private PartyBitMask _spreadMask;
    private PartyBitMask _stackMask;
    private float _flamesEndSec;

    /// <summary>构造 P6 圣翼与黑白炎组件。</summary>
    public Dsw2P6HallowedAndFlamesComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _wingsActive = false;
        _spreadMask = PartyBitMask.Empty;
        _stackMask = PartyBitMask.Empty;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)DSW2Module.Aid.HallowedWingsLN or (uint)DSW2Module.Aid.HallowedWingsLF
            or (uint)DSW2Module.Aid.HallowedWingsRN or (uint)DSW2Module.Aid.HallowedWingsRF)
        {
            var isLeft = cast.ActionId is (uint)DSW2Module.Aid.HallowedWingsLN or (uint)DSW2Module.Aid.HallowedWingsLF;
            var offsetDir = SdkMath.DirectionFromFacing(SdkMath.NormalizeSignedAngle(cast.RotationRad + (isLeft ? MathF.PI * 0.5f : -MathF.PI * 0.5f)));
            _wingsActive = true;
            _wingsOrigin = caster.PosXZ + (offsetDir * 11.0f);
            _wingsFacing = cast.RotationRad;
            _wingsEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 7.5f;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)DSW2Module.Aid.HallowedWingsLN or (uint)DSW2Module.Aid.HallowedWingsLF
            or (uint)DSW2Module.Aid.HallowedWingsRN or (uint)DSW2Module.Aid.HallowedWingsRF)
        {
            _wingsActive = false;
        }
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
        if ((uint)slot >= 8u)
            return;

        if (status.StatusId == (uint)DSW2Module.Sid.SpreadingFlames)
        {
            _spreadMask = _spreadMask.With(slot);
            _flamesEndSec = nowSec + MathF.Max(4f, status.RemainingSec);
        }
        else if (status.StatusId == (uint)DSW2Module.Sid.EntangledFlames)
        {
            _stackMask = _stackMask.With(slot);
            _flamesEndSec = nowSec + MathF.Max(4f, status.RemainingSec);
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_wingsActive)
            sink.SubmitHazard(SdkHazardSpec.Rect(_wingsOrigin, _wingsFacing, 50f, 11f, world.NowSec, _wingsEndSec, id: 279410u, dangerWeight: 5.0f));

        if (!_spreadMask.IsEmpty && world.NowSec <= _flamesEndSec)
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = 297390u,
                StatusId = (uint)DSW2Module.Sid.SpreadingFlames,
                AffectedPartyMask = _spreadMask,
                RadiusYalms = 5.0f,
                ResolveAtSec = _flamesEndSec,
                RequiresSpread = true
            });
        }
    }
}

/// <summary>
/// P7 骑神托尔丹三一（Trinity：MT 暗 / OT 光 / 最近点名 3y 圆形引导）组件。
/// </summary>
internal sealed class Dsw2P7TrinityComponent : EncounterComponent
{
    /// <summary>构造 P7 三一组件。</summary>
    public Dsw2P7TrinityComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!world.HasPrimaryBoss || world.PrimaryBoss.DataId != (uint)DSW2Module.Oid.DragonKingThordan)
            return;

        var bossPos = world.PrimaryBoss.PosXZ;
        for (var i = 0; i < world.Party.Length; i++)
        {
            var m = world.Party[i];
            if (m.IsDead || m.EntityId == world.Player.EntityId || m.Role != JobRole.Tank)
                continue;

            sink.SubmitHazard(SdkHazardSpec.Circle(m.PosXZ, 3.5f, world.NowSec + 0.5f, world.NowSec + 2.5f, SdkHazardCertainty.AllyOwnedDynamic, m.EntityId, 280630u + (uint)i));
        }

        // 若本地玩家不是坦克，默认提醒靠近 Boss 背后避免误抢双 T 扇区
        if (world.Player.Role != JobRole.Tank && Vector2.DistanceSquared(world.Player.PosXZ, bossPos) < 9f)
        {
            sink.SubmitCombatHint(new SdkCombatHintSpec
            {
                Kind = SdkCombatHintKind.Mitigation,
                SourceEntityId = world.PrimaryBoss.EntityId,
                ActionOrStatusId = (uint)DSW2Module.Aid.TrinityAOE3,
                TriggerAtSec = world.NowSec + 2.0f,
                Severity = 3,
                HintCode = "dsw2_p7_trinity_bait"
            });
        }
    }
}

/// <summary>
/// P7 百亿核爆之刃三叉地火（ExaflaresEdge：每起点按 前/左/右 3 方向展开 6 跳，半径 6y、步距 7y、间隔 1.9s）组件。
/// 同步发射 <see cref="SdkHazardSpec"/> 与 <see cref="SdkTrailingWaveSpec"/>，支持 <c>ActionEffect</c> 实测解封穿尾。
/// </summary>
internal sealed class Dsw2P7ExaflaresEdgeComponent : EncounterComponent
{
    private struct BranchLine
    {
        public uint Id;
        public Vector2 NextOriginXZ;
        public Vector2 DirXZ;
        public Vector2 StepVecXZ;
        public float NextHitSec;
        public int StepsLeft;
        public float LastConfirmedSec;
    }

    private readonly BranchLine[] _lines = new BranchLine[18];
    private int _count;

    /// <summary>构造 P7 三叉地火组件。</summary>
    public Dsw2P7ExaflaresEdgeComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_lines, 0, _count);
        _count = 0;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != (uint)DSW2Module.Aid.ExaflaresEdgeFirst)
            return;

        var fwd = SdkMath.DirectionFromFacing(cast.RotationRad);
        var orthoL = new Vector2(fwd.Y, -fwd.X);
        var orthoR = new Vector2(-fwd.Y, fwd.X);
        var firstHit = cast.EndSec > nowSec ? cast.EndSec : nowSec + 6.9f;
        var baseId = unchecked((uint)caster.EntityId) * 4u;

        AddBranch(baseId, caster.PosXZ, fwd, firstHit);
        AddBranch(baseId + 1u, caster.PosXZ, orthoL, firstHit);
        AddBranch(baseId + 2u, caster.PosXZ, orthoR, firstHit);
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is not ((uint)DSW2Module.Aid.ExaflaresEdgeFirst or (uint)DSW2Module.Aid.ExaflaresEdgeRest))
            return;

        var pos = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
        for (var i = _count - 1; i >= 0; i--)
        {
            if (Vector2.DistanceSquared(_lines[i].NextOriginXZ, pos) <= 2.25f)
                Advance(i, nowSec, confirmed: true);
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec > _lines[i].NextHitSec + 0.15f)
                Advance(i, world.NowSec, confirmed: false);
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            ref readonly var line = ref _lines[i];
            var show = Math.Min(line.StepsLeft, 2);
            for (var s = 0; s < show; s++)
            {
                var pos = line.NextOriginXZ + (line.StepVecXZ * s);
                var hitSec = line.NextHitSec + (1.9f * s);
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    pos,
                    6.0f,
                    MathF.Max(world.NowSec, hitSec - 0.6f),
                    hitSec,
                    id: 280600u + (uint)((i * 4) + s),
                    dangerWeight: 5.0f,
                    isTrailingWave: true,
                    actionEffectConfirmedAtSec: s == 0 ? line.LastConfirmedSec : 0f));
            }

            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = line.Id,
                OriginXZ = line.NextOriginXZ,
                DirectionXZ = line.DirXZ,
                RadiusYalms = 6.0f,
                StepDistanceYalms = 7.0f,
                IntervalSec = 1.9f,
                FirstHitAtSec = line.NextHitSec,
                RemainingSteps = line.StepsLeft,
                ActionEffectConfirmedAtSec = line.LastConfirmedSec
            });
        }
    }

    private void AddBranch(uint id, Vector2 origin, Vector2 dir, float firstHitSec)
    {
        if (_count >= _lines.Length)
            return;
        var unit = SdkMath.NormalizeOrDefault(dir, Vector2.UnitY);
        _lines[_count++] = new BranchLine
        {
            Id = id,
            NextOriginXZ = origin,
            DirXZ = unit,
            StepVecXZ = unit * 7.0f,
            NextHitSec = firstHitSec,
            StepsLeft = 6,
            LastConfirmedSec = 0f
        };
    }

    private void Advance(int index, float nowSec, bool confirmed)
    {
        ref var line = ref _lines[index];
        line.NextOriginXZ += line.StepVecXZ;
        line.NextHitSec = confirmed ? nowSec + 1.9f : line.NextHitSec + 1.9f;
        if (confirmed)
            line.LastConfirmedSec = nowSec;
        line.StepsLeft--;

        if (line.StepsLeft <= 0)
        {
            var rem = _count - index - 1;
            if (rem > 0)
                Array.Copy(_lines, index + 1, _lines, index, rem);
            _lines[--_count] = default;
        }
    }
}

/// <summary>
/// P7 阿斯卡隆火剑/冰剑（Flames/Ice of Ascalon，ExtraParam 0x12A=钢铁 / 0x12B=月环）组件。
/// </summary>
internal sealed class Dsw2P7FlamesIceComponent : EncounterComponent
{
    private bool _active;
    private bool _isFireCircle;
    private Vector2 _originXZ;
    private float _endSec;

    /// <summary>构造 P7 冰火剑组件。</summary>
    public Dsw2P7FlamesIceComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset() => _active = false;

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId != (uint)DSW2Module.Sid.GenericMechanic)
            return;

        if (status.ExtraParam is 0x12A or 0x12B)
        {
            _active = true;
            _isFireCircle = status.ExtraParam == 0x12A;
            _originXZ = actor.PosXZ;
            _endSec = nowSec + 6.5f;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)DSW2Module.Aid.FlamesOfAscalon or (uint)DSW2Module.Aid.IceOfAscalon)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        if (_isFireCircle)
            sink.SubmitHazard(SdkHazardSpec.Circle(_originXZ, 8.0f, world.NowSec, _endSec, id: 280490u, dangerWeight: 4.5f));
        else
            sink.SubmitHazard(SdkHazardSpec.Donut(_originXZ, 8.0f, 50.0f, world.NowSec, _endSec, id: 280500u, dangerWeight: 4.5f));
    }
}
