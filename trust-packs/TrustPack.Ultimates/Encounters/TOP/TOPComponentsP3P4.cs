using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// TOP P3 你好世界（Hello World）4 轮闭环传染展开组件：
/// 追踪全员红蓝毒 / 远近线 / 大圈 / 分摊四轮轮转角色并写入 <see cref="EncounterBlackboard"/>，同时提交 <see cref="SdkDebuffWaveSpec"/>、红蓝塔槽位与近远线双边距离带。
/// </summary>
internal sealed class TopP3HelloWorldComponent : EncounterComponent
{
    private const byte RoleNone = 0;
    private const byte RoleDefamation = 1;
    private const byte RoleRemoteTether = 2;
    private const byte RoleStack = 3;
    private const byte RoleLocalTether = 4;

    private static readonly ulong KeyHwRound = SdkMath.Fnv1a64("top_p3_hw_round");
    private static readonly ulong KeyHwDefamationMask = SdkMath.Fnv1a64("top_p3_hw_defamation_mask");
    private static readonly ulong KeyHwStackMask = SdkMath.Fnv1a64("top_p3_hw_stack_mask");
    private static readonly ulong KeyHwRotMask = SdkMath.Fnv1a64("top_p3_hw_rot_mask");

    private struct TowerEntry
    {
        public Vector2 PosXZ;
        public bool IsRed;
        public float EndSec;
    }

    private readonly byte[] _initialRoles = new byte[8];
    private readonly byte[] _initialRots = new byte[8]; // 1=Red, 2=Blue
    private readonly TowerEntry[] _towers = new TowerEntry[8];
    private int _towerCount;
    private byte _defamationColor; // 1=Red, 2=Blue
    private float _nextWaveEndSec;

    /// <summary>构造 TOP P3 你好世界组件。</summary>
    public TopP3HelloWorldComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>已结算的塔总数（每轮 4 座，共 16 座）。</summary>
    public int NumTowersResolved { get; private set; }

    /// <summary>已结算的红蓝毒爆发数。</summary>
    public int NumRotExplodes { get; private set; }

    /// <summary>当前传染轮次（0..3）。</summary>
    public int CurrentRound => Math.Clamp(NumTowersResolved >> 2, 0, 3);

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_initialRoles, 0, _initialRoles.Length);
        Array.Clear(_initialRots, 0, _initialRots.Length);
        Array.Clear(_towers, 0, _towers.Length);
        _towerCount = 0;
        _defamationColor = 0;
        _nextWaveEndSec = 0f;
        NumTowersResolved = 0;
        NumRotExplodes = 0;
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
        if ((uint)slot >= 8u)
            return;

        switch (status.StatusId)
        {
            case (uint)TOPModule.Sid.HWPrepDefamation:
            case (uint)TOPModule.Sid.HWDefamation:
                if (_initialRoles[slot] == RoleNone)
                    _initialRoles[slot] = RoleDefamation;
                if (_initialRots[slot] != 0)
                    _defamationColor = _initialRots[slot];
                _nextWaveEndSec = nowSec + MathF.Max(4f, status.RemainingSec);
                break;

            case (uint)TOPModule.Sid.HWPrepStack:
            case (uint)TOPModule.Sid.HWStack:
                if (_initialRoles[slot] == RoleNone)
                    _initialRoles[slot] = RoleStack;
                _nextWaveEndSec = nowSec + MathF.Max(4f, status.RemainingSec);
                break;

            case (uint)TOPModule.Sid.HWPrepRemoteTether:
            case (uint)TOPModule.Sid.HWRemoteTether:
                if (_initialRoles[slot] == RoleNone && (status.RemainingSec <= 0f || status.RemainingSec < 30f))
                    _initialRoles[slot] = RoleRemoteTether;
                break;

            case (uint)TOPModule.Sid.HWPrepLocalTether:
            case (uint)TOPModule.Sid.HWLocalTether:
                if (_initialRoles[slot] == RoleNone && (status.RemainingSec <= 0f || status.RemainingSec < 30f))
                    _initialRoles[slot] = RoleLocalTether;
                break;

            case (uint)TOPModule.Sid.HWPrepRedRot:
            case (uint)TOPModule.Sid.HWRedRot:
                _initialRots[slot] = 1;
                if (_initialRoles[slot] == RoleDefamation)
                    _defamationColor = 1;
                break;

            case (uint)TOPModule.Sid.HWPrepBlueRot:
            case (uint)TOPModule.Sid.HWBlueRot:
                _initialRots[slot] = 2;
                if (_initialRoles[slot] == RoleDefamation)
                    _defamationColor = 2;
                break;
        }

        SyncBlackboard();
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)TOPModule.Aid.HWRedTower or (uint)TOPModule.Aid.HWBlueTower)
        {
            if (_towerCount < _towers.Length)
            {
                var pos = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
                var endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 10f;
                _towers[_towerCount++] = new TowerEntry
                {
                    PosXZ = pos,
                    IsRed = cast.ActionId == (uint)TOPModule.Aid.HWRedTower,
                    EndSec = endSec
                };
                _nextWaveEndSec = endSec;
            }
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)TOPModule.Aid.HWRedTower or (uint)TOPModule.Aid.HWBlueTower)
        {
            NumTowersResolved++;
            RemoveTowerNear(caster.PosXZ);
            SyncBlackboard();
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)TOPModule.Aid.HWRedRot or (uint)TOPModule.Aid.HWBlueRot)
        {
            NumRotExplodes++;
            SyncBlackboard();
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _towerCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _towers[i].EndSec + 0.2f)
                RemoveTowerAt(i);
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (NumTowersResolved >= 16)
            return;

        var nowSec = world.NowSec;
        var round = CurrentRound;
        var resolveSec = _nextWaveEndSec > nowSec ? _nextWaveEndSec : nowSec + 8f;

        var defamationMask = PartyBitMask.Empty;
        var stackMask = PartyBitMask.Empty;
        var remoteMask = PartyBitMask.Empty;
        var localMask = PartyBitMask.Empty;

        for (var s = 0; s < 8; s++)
        {
            var role = RoleForRound(s, round);
            switch (role)
            {
                case RoleDefamation:
                    defamationMask = defamationMask.With(s);
                    break;
                case RoleStack:
                    stackMask = stackMask.With(s);
                    break;
                case RoleRemoteTether:
                    remoteMask = remoteMask.With(s);
                    break;
                case RoleLocalTether:
                    localMask = localMask.With(s);
                    break;
            }
        }

        // 4 轮闭环传染 Debuff 波次展开。
        if (!defamationMask.IsEmpty)
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = (uint)(0x7B5700 + round),
                StatusId = (uint)TOPModule.Sid.HWDefamation,
                AffectedPartyMask = defamationMask,
                RadiusYalms = 20f,
                ResolveAtSec = resolveSec,
                RequiresSpread = true
            });
        }

        if (!stackMask.IsEmpty)
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = (uint)(0x7B5600 + round),
                StatusId = (uint)TOPModule.Sid.HWStack,
                AffectedPartyMask = stackMask,
                RadiusYalms = 5f,
                ResolveAtSec = resolveSec,
                RequiresStack = true
            });
        }

        // 当前轮次红蓝塔提交。
        var selfSlot = world.PlayerSlot;
        var selfRole = (uint)selfSlot < 8u ? RoleForRound(selfSlot, round) : RoleNone;
        if (_towerCount > 0)
        {
            var roleOrder = Module.ActiveStrategy.RolePriorityOrder;
            var slots = default(SdkSlotBuffer8);
            byte slotCount = 0;
            for (var i = 0; i < _towerCount && slotCount < 8; i++)
            {
                ref readonly var t = ref _towers[i];
                var isDefTower = (_defamationColor == 1 && t.IsRed) || (_defamationColor == 2 && !t.IsRed);
                var requiredRole = isDefTower ? RoleDefamation : RoleStack;

                if (selfRole != RoleNone && selfRole != requiredRole)
                {
                    sink.SubmitHazard(SdkHazardSpec.Circle(
                        t.PosXZ,
                        6f,
                        nowSec,
                        t.EndSec,
                        id: (uint)(0x7B5F00 + i),
                        dangerWeight: 4f));
                }

                var pref = roleOrder[slotCount % roleOrder.Length];
                slots[slotCount] = new SdkSlotCandidate
                {
                    SlotIndex = slotCount,
                    AnchorXZ = t.PosXZ,
                    CoreRadiusYalms = 6f,
                    PairGroupId = requiredRole,
                    PreferredPosition = pref,
                    AllowedPositions = PartyPositionMask.All,
                    IsVitalSlot = true,
                    UptimeAffinity = isDefTower ? SlotUptimeAffinity.OuterBait : SlotUptimeAffinity.MeleeMaxUptime
                };
                slotCount++;
            }

            if (slotCount > 0)
            {
                sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
                {
                    RuleId = (uint)TOPModule.Aid.LatentDefect,
                    StageIndex = (byte)round,
                    Mode = SdkSlotAssignmentMode.PriorityQueue,
                    SlotCount = slotCount,
                    Slots = slots,
                    ResolveAtSec = resolveSec,
                    AllowedPartyMask = PartyBitMask.All8
                });
            }
        }

        // 近远线距离带提示（Local 靠近拉断 <= 6y，Remote 拉远 >= 24y）。
        if (selfRole == RoleLocalTether && !localMask.IsEmpty)
        {
            sink.SubmitCoupledBand(new SdkCoupledBandSpec
            {
                RuleId = (uint)TOPModule.TetherId.HWLocalTether,
                Kind = SdkCoupledBandKind.PairDistanceBand,
                AnchorXZ = world.Arena.CenterXZ,
                MinDistanceYalms = 0f,
                MaxDistanceYalms = 6f,
                StartSec = nowSec,
                EndSec = resolveSec,
                Weight = 6f
            });
        }
        else if (selfRole == RoleRemoteTether && !remoteMask.IsEmpty)
        {
            sink.SubmitCoupledBand(new SdkCoupledBandSpec
            {
                RuleId = (uint)TOPModule.TetherId.HWRemoteTether,
                Kind = SdkCoupledBandKind.PairDistanceBand,
                AnchorXZ = world.Arena.CenterXZ,
                MinDistanceYalms = 24f,
                MaxDistanceYalms = 0f,
                StartSec = nowSec,
                EndSec = resolveSec,
                Weight = 6f
            });
        }
    }

    private byte RoleForRound(int slot, int round)
    {
        var init = _initialRoles[slot];
        if (init == RoleNone)
            return RoleNone;
        // 4 轮顺序闭环轮转：Defamation(1) -> RemoteTether(2) -> Stack(3) -> LocalTether(4) -> Defamation(1)
        return (byte)(((init - 1 + round) & 3) + 1);
    }

    private void SyncBlackboard()
    {
        var round = CurrentRound;
        var defMask = PartyBitMask.Empty;
        var stkMask = PartyBitMask.Empty;
        var rotMask = PartyBitMask.Empty;
        for (var s = 0; s < 8; s++)
        {
            var r = RoleForRound(s, round);
            if (r == RoleDefamation)
                defMask = defMask.With(s);
            else if (r == RoleStack)
                stkMask = stkMask.With(s);
            if (_initialRots[s] != 0)
                rotMask = rotMask.With(s);
        }

        Blackboard.SetInt64(KeyHwRound, round);
        Blackboard.SetBitMask(KeyHwDefamationMask, defMask);
        Blackboard.SetBitMask(KeyHwStackMask, stkMask);
        Blackboard.SetBitMask(KeyHwRotMask, rotMask);
    }

    private void RemoveTowerNear(Vector2 posXZ)
    {
        for (var i = _towerCount - 1; i >= 0; i--)
        {
            if (Vector2.DistanceSquared(_towers[i].PosXZ, posXZ) <= 4f)
            {
                RemoveTowerAt(i);
                return;
            }
        }
        if (_towerCount > 0)
            RemoveTowerAt(0);
    }

    private void RemoveTowerAt(int index)
    {
        var rem = _towerCount - index - 1;
        if (rem > 0)
            Array.Copy(_towers, index + 1, _towers, index, rem);
        _towers[--_towerCount] = default;
    }
}

/// <summary>
/// TOP P3 过采样波动炮（Oversampled Wave Cannon）组件：
/// 追踪 Boss 左右半场屏幕与 3 名玩家左右屏幕点名，提交半场矩形危险与扇形分散引导。
/// </summary>
internal sealed class TopP3OversampledWaveCannonComponent : EncounterComponent
{
    private bool _bossActive;
    private Vector2 _bossOriginXZ;
    private float _bossCleaveFacingRad;
    private float _endSec;
    private PartyBitMask _rightMonitors;
    private PartyBitMask _leftMonitors;

    /// <summary>构造 TOP P3 过采样波动炮组件。</summary>
    public TopP3OversampledWaveCannonComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _bossActive = false;
        _bossOriginXZ = Vector2.Zero;
        _bossCleaveFacingRad = 0f;
        _endSec = 0f;
        _rightMonitors = PartyBitMask.Empty;
        _leftMonitors = PartyBitMask.Empty;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)TOPModule.Aid.OversampledWaveCannonR)
        {
            _bossActive = true;
            _bossOriginXZ = caster.PosXZ;
            _bossCleaveFacingRad = SdkMath.NormalizeSignedAngle(cast.RotationRad - (MathF.PI * 0.5f));
            _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 10f;
        }
        else if (cast.ActionId == (uint)TOPModule.Aid.OversampledWaveCannonL)
        {
            _bossActive = true;
            _bossOriginXZ = caster.PosXZ;
            _bossCleaveFacingRad = SdkMath.NormalizeSignedAngle(cast.RotationRad + (MathF.PI * 0.5f));
            _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 10f;
        }
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
        if ((uint)slot >= 8u)
            return;

        if (status.StatusId == (uint)TOPModule.Sid.OversampledWaveCannonLoadingR)
            _rightMonitors = _rightMonitors.With(slot);
        else if (status.StatusId == (uint)TOPModule.Sid.OversampledWaveCannonLoadingL)
            _leftMonitors = _leftMonitors.With(slot);
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)TOPModule.Aid.OversampledWaveCannonAOE)
            Reset();
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_bossActive)
            return;

        sink.SubmitHazard(SdkHazardSpec.Rect(
            _bossOriginXZ,
            _bossCleaveFacingRad,
            50f,
            50f,
            world.NowSec,
            _endSec,
            id: (uint)TOPModule.Aid.OversampledWaveCannonR,
            dangerWeight: 4f));

        for (var i = 0; i < world.Party.Length; i++)
        {
            var m = world.Party[i];
            var slot = m.PartySlot >= 0 ? m.PartySlot : i;
            if (m.EntityId == world.Player.EntityId)
                continue;

            var isRight = _rightMonitors.Has(slot);
            var isLeft = _leftMonitors.Has(slot);
            if (!isRight && !isLeft)
                continue;

            var cleaveDir = SdkMath.NormalizeSignedAngle(m.FacingRad + (isRight ? -MathF.PI * 0.5f : MathF.PI * 0.5f));
            sink.SubmitHazard(SdkHazardSpec.Rect(
                m.PosXZ,
                cleaveDir,
                40f,
                20f,
                world.NowSec,
                _endSec,
                certainty: SdkHazardCertainty.AllyOwnedDynamic,
                ownerEntityId: m.EntityId,
                id: (uint)(0x7B6D00 + slot),
                dangerWeight: 3f));
        }
    }
}

/// <summary>
/// TOP P4 波动炮（Wave Cannon）多波穿尾与分摊/分散组件：
/// 追踪 3 轮八方引导射线（Protean）+ 地面残影射线 + 双组直线分摊与中心同心穿尾，ActionEffect 实测确认推进。
/// </summary>
internal sealed class TopP4WaveCannonComponent : EncounterComponent
{
    private const int MaxRects = 16;

    private struct RectEntry
    {
        public ulong CasterId;
        public Vector2 OriginXZ;
        public float FacingRad;
        public float StartSec;
        public float EndSec;
    }

    private readonly RectEntry[] _rects = new RectEntry[MaxRects];
    private int _rectCount;
    private ulong _stackTarget1;
    private ulong _stackTarget2;
    private float _stackEndSec;
    private float _lastConfirmedSec;
    private int _waveIndex;

    /// <summary>构造 TOP P4 波动炮组件。</summary>
    public TopP4WaveCannonComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>已完成波动炮波次计数。</summary>
    public int WaveIndex => _waveIndex;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_rects, 0, _rects.Length);
        _rectCount = 0;
        _stackTarget1 = 0UL;
        _stackTarget2 = 0UL;
        _stackEndSec = 0f;
        _lastConfirmedSec = 0f;
        _waveIndex = 0;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)TOPModule.Aid.P4WaveCannonProteanAOE && _rectCount < MaxRects)
        {
            _rects[_rectCount++] = new RectEntry
            {
                CasterId = caster.EntityId,
                OriginXZ = caster.PosXZ,
                FacingRad = cast.RotationRad,
                StartSec = nowSec,
                EndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 5.3f
            };
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        switch (cast.ActionId)
        {
            case (uint)TOPModule.Aid.P4WaveCannonStackTarget:
                if (_stackTarget1 == 0UL)
                    _stackTarget1 = cast.TargetEntityId;
                else
                    _stackTarget2 = cast.TargetEntityId;
                _stackEndSec = nowSec + 5.5f;
                break;

            case (uint)TOPModule.Aid.P4WaveCannonProtean:
            case (uint)TOPModule.Aid.P4WaveCannonProteanAOE:
                _lastConfirmedSec = nowSec;
                _waveIndex++;
                if (cast.ActionId == (uint)TOPModule.Aid.P4WaveCannonProteanAOE)
                    _rectCount = 0;
                break;

            case (uint)TOPModule.Aid.P4WaveCannonStack:
                _lastConfirmedSec = nowSec;
                _stackTarget1 = 0UL;
                _stackTarget2 = 0UL;
                break;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _rectCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _rects[i].EndSec + 0.15f)
            {
                var rem = _rectCount - i - 1;
                if (rem > 0)
                    Array.Copy(_rects, i + 1, _rects, i, rem);
                _rects[--_rectCount] = default;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;
        var center = world.Arena.Shape != SdkArenaShape.Unbounded ? world.Arena.CenterXZ : new Vector2(100f, 100f);

        for (var i = 0; i < _rectCount; i++)
        {
            ref readonly var r = ref _rects[i];
            sink.SubmitHazard(SdkHazardSpec.Rect(
                r.OriginXZ,
                r.FacingRad,
                100f,
                3f,
                r.StartSec,
                r.EndSec,
                id: (uint)(0x7B8000 + i),
                dangerWeight: 3f));
        }

        if (_rectCount > 0 || _waveIndex > 0)
        {
            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = (uint)TOPModule.Aid.P4WaveCannonProteanAOE,
                OriginXZ = center,
                DirectionXZ = new Vector2(0f, 1f),
                RadiusYalms = 6f,
                StepDistanceYalms = 6f,
                IntervalSec = 2f,
                FirstHitAtSec = nowSec + 2f,
                RemainingSteps = Math.Max(1, 4 - (_waveIndex & 3)),
                ActionEffectConfirmedAtSec = _lastConfirmedSec
            });
        }

        if (_stackTarget1 != 0UL && world.TryFindActor(_stackTarget1, out var t1))
        {
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.StackOnAlly,
                TargetXZ = t1.PosXZ,
                RadiusYalms = 3f,
                TargetEntityId = _stackTarget1,
                Weight = 7f,
                StartSec = nowSec,
                EndSec = _stackEndSec > nowSec ? _stackEndSec : nowSec + 4f,
                IsMandatory = true
            });
        }
    }
}
