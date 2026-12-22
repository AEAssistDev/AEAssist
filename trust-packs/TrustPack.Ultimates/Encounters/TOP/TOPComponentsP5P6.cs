using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// TOP 跨阶段 Dynamis 层数与 Hello Near/Distant World 持久追踪器（<see cref="KeepOnPhaseChange"/> = <c>true</c>）：
/// 将全员 <see cref="TOPModule.Sid.QuickeningDynamis"/> 层数与 <see cref="TOPModule.Sid.HelloNearWorld"/>/<see cref="TOPModule.Sid.HelloDistantWorld"/> 持久写入 <see cref="EncounterBlackboard"/>，
/// 供 P5 Delta / Sigma / Omega 三连运动会跨阶段动态排位读取。
/// </summary>
internal sealed class TopDynamisTracker : EncounterComponent
{
    /// <summary>黑板键：打包后的 8 人 Dynamis 层数（每槽 4 bit）。</summary>
    public static readonly ulong KeyDynamisStacksPacked = SdkMath.Fnv1a64("top_dynamis_stacks_packed");

    /// <summary>黑板键：达到 2 层及以上 Dynamis 的成员位掩码。</summary>
    public static readonly ulong KeyDynamisHighMask = SdkMath.Fnv1a64("top_dynamis_high_mask");

    /// <summary>黑板键：持有 Hello Near World 的成员位掩码。</summary>
    public static readonly ulong KeyHelloNearMask = SdkMath.Fnv1a64("top_dynamis_near_mask");

    /// <summary>黑板键：持有 Hello Distant World 的成员位掩码。</summary>
    public static readonly ulong KeyHelloDistantMask = SdkMath.Fnv1a64("top_dynamis_distant_mask");

    /// <summary>黑板键：Hello Near World 当前持有者 EntityId。</summary>
    public static readonly ulong KeyHelloNearEntity = SdkMath.Fnv1a64("top_dynamis_near_entity");

    /// <summary>黑板键：Hello Distant World 当前持有者 EntityId。</summary>
    public static readonly ulong KeyHelloDistantEntity = SdkMath.Fnv1a64("top_dynamis_distant_entity");

    /// <summary>黑板键：已观测到的转阶段次数。</summary>
    public static readonly ulong KeyPhaseChanges = SdkMath.Fnv1a64("top_dynamis_phase_changes");

    private readonly byte[] _dynamisStacks = new byte[8];
    private PartyBitMask _nearMask;
    private PartyBitMask _distantMask;
    private ulong _nearEntityId;
    private ulong _distantEntityId;
    private int _phaseChangeCount;

    /// <summary>构造 TOP 跨阶段 Dynamis 追踪器。</summary>
    public TopDynamisTracker(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>跨阶段永久保留。</summary>
    public override bool KeepOnPhaseChange => true;

    /// <summary>累计观测到的转阶段次数。</summary>
    public int PhaseChangeCount => _phaseChangeCount;

    /// <summary>读取指定槽位当前的 Dynamis 层数。</summary>
    public byte GetStacks(int slot) => (uint)slot < 8u ? _dynamisStacks[slot] : (byte)0;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_dynamisStacks, 0, _dynamisStacks.Length);
        _nearMask = PartyBitMask.Empty;
        _distantMask = PartyBitMask.Empty;
        _nearEntityId = 0UL;
        _distantEntityId = 0UL;
        _phaseChangeCount = 0;
    }

    /// <inheritdoc />
    public override void OnPhaseChanged(string oldPhaseId, string newPhaseId)
    {
        _phaseChangeCount++;
        Blackboard.SetInt64(KeyPhaseChanges, _phaseChangeCount);
        SyncToBlackboard();
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
        if ((uint)slot >= 8u)
            return;

        switch (status.StatusId)
        {
            case (uint)TOPModule.Sid.QuickeningDynamis:
                var stacks = status.Stacks > 0 ? status.Stacks : (byte)(status.ExtraParam > 0 ? status.ExtraParam : 1);
                _dynamisStacks[slot] = Math.Clamp(stacks, (byte)1, (byte)3);
                SyncToBlackboard();
                break;

            case (uint)TOPModule.Sid.HelloNearWorld:
                _nearMask = _nearMask.With(slot);
                _nearEntityId = actor.EntityId;
                SyncToBlackboard();
                break;

            case (uint)TOPModule.Sid.HelloDistantWorld:
                _distantMask = _distantMask.With(slot);
                _distantEntityId = actor.EntityId;
                SyncToBlackboard();
                break;
        }
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
        if ((uint)slot >= 8u)
            return;

        if (status.StatusId == (uint)TOPModule.Sid.HelloNearWorld)
        {
            _nearMask = _nearMask.Without(slot);
            if (_nearEntityId == actor.EntityId)
                _nearEntityId = 0UL;
            SyncToBlackboard();
        }
        else if (status.StatusId == (uint)TOPModule.Sid.HelloDistantWorld)
        {
            _distantMask = _distantMask.Without(slot);
            if (_distantEntityId == actor.EntityId)
                _distantEntityId = 0UL;
            SyncToBlackboard();
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        var changed = false;
        for (var i = 0; i < world.Statuses.Length; i++)
        {
            var st = world.Statuses[i];
            if (st.StatusId != (uint)TOPModule.Sid.QuickeningDynamis
                && st.StatusId != (uint)TOPModule.Sid.HelloNearWorld
                && st.StatusId != (uint)TOPModule.Sid.HelloDistantWorld)
            {
                continue;
            }

            if (!world.TryFindPartySlot(st.TargetEntityId, out var slot) || (uint)slot >= 8u)
                continue;

            if (st.StatusId == (uint)TOPModule.Sid.QuickeningDynamis)
            {
                var stacks = st.Stacks > 0 ? st.Stacks : (byte)(st.ExtraParam > 0 ? st.ExtraParam : 1);
                stacks = Math.Clamp(stacks, (byte)1, (byte)3);
                if (_dynamisStacks[slot] != stacks)
                {
                    _dynamisStacks[slot] = stacks;
                    changed = true;
                }
            }
            else if (st.StatusId == (uint)TOPModule.Sid.HelloNearWorld)
            {
                if (!_nearMask.Has(slot) || _nearEntityId != st.TargetEntityId)
                {
                    _nearMask = _nearMask.With(slot);
                    _nearEntityId = st.TargetEntityId;
                    changed = true;
                }
            }
            else if (st.StatusId == (uint)TOPModule.Sid.HelloDistantWorld)
            {
                if (!_distantMask.Has(slot) || _distantEntityId != st.TargetEntityId)
                {
                    _distantMask = _distantMask.With(slot);
                    _distantEntityId = st.TargetEntityId;
                    changed = true;
                }
            }
        }

        if (changed)
            SyncToBlackboard();
    }

    private void SyncToBlackboard()
    {
        long packed = 0L;
        var highMask = PartyBitMask.Empty;
        for (var i = 0; i < 8; i++)
        {
            var s = _dynamisStacks[i];
            packed |= ((long)(s & 0xF)) << (i * 4);
            if (s >= 2)
                highMask = highMask.With(i);
        }

        Blackboard.SetInt64(KeyDynamisStacksPacked, packed);
        Blackboard.SetBitMask(KeyDynamisHighMask, highMask);
        Blackboard.SetBitMask(KeyHelloNearMask, _nearMask);
        Blackboard.SetBitMask(KeyHelloDistantMask, _distantMask);
        Blackboard.SetEntityId(KeyHelloNearEntity, _nearEntityId);
        Blackboard.SetEntityId(KeyHelloDistantEntity, _distantEntityId);
    }
}

/// <summary>
/// TOP P5 欧米茄三连运动会（Delta / Sigma / Omega）统一编排组件：
/// 从 <see cref="EncounterBlackboard"/> 读取 <see cref="TopDynamisTracker"/> 持久化的全员 Dynamis 层数与 Near/Distant 状态，
/// 驱动近远线距离带、Sigma 击退逆像、分身安全区观测（<see cref="SdkCloneProjectionSpec"/>）与动态层数排位（<see cref="SdkSlotAssignmentMode.DynamicStackRank"/>）。
/// </summary>
internal sealed class TopP5DynamisTrioComponent : EncounterComponent
{
    private const int MaxCloneAoes = 8;

    private struct CloneProj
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

    private readonly CloneProj[] _clones = new CloneProj[MaxCloneAoes];
    private readonly Vector2[] _sigmaTowers = new Vector2[6];
    private int _cloneCount;
    private int _sigmaTowerCount;

    private int _activeSubPhase; // 1=Delta, 2=Sigma, 3=Omega
    private int _activeGlitch;   // 0=None, 1=Mid, 2=Remote
    private bool _selfHasLocalTether;
    private bool _selfHasRemoteTether;
    private ulong _selfTetherPartnerId;
    private float _tetherEndSec;
    private bool _sigmaKnockbackActive;
    private float _sigmaKnockbackEndSec;
    private bool _swivelActive;
    private Vector2 _swivelOriginXZ;
    private float _swivelFacingRad;
    private float _swivelEndSec;

    /// <summary>构造 TOP P5 欧米茄三连运动会组件。</summary>
    public TopP5DynamisTrioComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>当前 P5 子运动会阶段（1=Delta, 2=Sigma, 3=Omega）。</summary>
    public int ActiveSubPhase => _activeSubPhase;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_clones, 0, _clones.Length);
        Array.Clear(_sigmaTowers, 0, _sigmaTowers.Length);
        _cloneCount = 0;
        _sigmaTowerCount = 0;
        _activeSubPhase = 0;
        _activeGlitch = 0;
        _selfHasLocalTether = false;
        _selfHasRemoteTether = false;
        _selfTetherPartnerId = 0UL;
        _tetherEndSec = 0f;
        _sigmaKnockbackActive = false;
        _sigmaKnockbackEndSec = 0f;
        _swivelActive = false;
        _swivelEndSec = 0f;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        var endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 6f;
        switch (cast.ActionId)
        {
            case (uint)TOPModule.Aid.RunMiDeltaVersion:
                _activeSubPhase = 1;
                _sigmaTowerCount = 0;
                break;

            case (uint)TOPModule.Aid.RunMiSigmaVersion:
                _activeSubPhase = 2;
                _sigmaTowerCount = 0;
                break;

            case (uint)TOPModule.Aid.RunMiOmegaVersion:
                _activeSubPhase = 3;
                _sigmaTowerCount = 0;
                break;

            case (uint)TOPModule.Aid.SwivelCannonR:
            case (uint)TOPModule.Aid.SwivelCannonL:
                _swivelActive = true;
                _swivelOriginXZ = caster.PosXZ;
                _swivelFacingRad = cast.RotationRad;
                _swivelEndSec = endSec;
                break;

            case (uint)TOPModule.Aid.Discharger:
                _sigmaKnockbackActive = true;
                _sigmaKnockbackEndSec = endSec;
                break;

            case (uint)TOPModule.Aid.OmegaDiffuseWaveCannonFront:
            case (uint)TOPModule.Aid.OmegaDiffuseWaveCannonSides:
                var baseRot = cast.ActionId == (uint)TOPModule.Aid.OmegaDiffuseWaveCannonFront
                    ? cast.RotationRad
                    : SdkMath.NormalizeSignedAngle(cast.RotationRad + (MathF.PI * 0.5f));
                AddCloneProj(caster.EntityId, caster.PosXZ, baseRot, SdkHazardShape.Cone, 100f, MathF.PI / 3f, 0f, endSec + 1.1f);
                AddCloneProj(caster.EntityId, caster.PosXZ, SdkMath.NormalizeSignedAngle(baseRot + MathF.PI), SdkHazardShape.Cone, 100f, MathF.PI / 3f, 0f, endSec + 1.1f);
                break;

            case (uint)TOPModule.Aid.BeyondStrength:
                AddCloneProj(caster.EntityId, caster.PosXZ, cast.RotationRad, SdkHazardShape.Donut, 40f, 10f, 0f, endSec);
                break;

            case (uint)TOPModule.Aid.EfficientBladework:
                AddCloneProj(caster.EntityId, caster.PosXZ, cast.RotationRad, SdkHazardShape.Circle, 10f, 0f, 0f, endSec);
                break;

            case (uint)TOPModule.Aid.SuperliminalSteel:
            case (uint)TOPModule.Aid.SuperliminalSteelL:
            case (uint)TOPModule.Aid.SuperliminalSteelR:
                AddCloneProj(caster.EntityId, caster.PosXZ, cast.RotationRad, SdkHazardShape.Rect, 40f, 40f, -4f, endSec);
                break;

            case (uint)TOPModule.Aid.OptimizedBlizzard:
                AddCloneProj(caster.EntityId, caster.PosXZ, cast.RotationRad, SdkHazardShape.Cross, 100f, 5f, 0f, endSec);
                break;
        }
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId is (uint)TOPModule.Oid.Tower2 or (uint)TOPModule.Oid.Tower3 && _sigmaTowerCount < _sigmaTowers.Length)
        {
            _sigmaTowers[_sigmaTowerCount++] = actor.PosXZ;
        }
    }

    /// <inheritdoc />
    public override void OnActorPlayActionTimeline(in EncounterActor actor, ushort timelineId, float nowSec)
    {
        if (timelineId != 0x1E43)
            return;

        var resolveSec = nowSec + 13.2f;
        if (actor.DataId == (uint)TOPModule.Oid.OmegaMP5)
        {
            if (actor.ModelState == 4)
                AddCloneProj(actor.EntityId, actor.PosXZ, actor.FacingRad, SdkHazardShape.Donut, 40f, 10f, 0f, resolveSec);
            else
                AddCloneProj(actor.EntityId, actor.PosXZ, actor.FacingRad, SdkHazardShape.Circle, 10f, 0f, 0f, resolveSec);
        }
        else if (actor.DataId == (uint)TOPModule.Oid.OmegaFP5)
        {
            if (actor.ModelState == 4)
            {
                AddCloneProj(actor.EntityId, actor.PosXZ, SdkMath.NormalizeSignedAngle(actor.FacingRad + (MathF.PI * 0.5f)), SdkHazardShape.Rect, 40f, 40f, -4f, resolveSec);
                AddCloneProj(actor.EntityId, actor.PosXZ, SdkMath.NormalizeSignedAngle(actor.FacingRad - (MathF.PI * 0.5f)), SdkHazardShape.Rect, 40f, 40f, -4f, resolveSec);
            }
            else
            {
                AddCloneProj(actor.EntityId, actor.PosXZ, actor.FacingRad, SdkHazardShape.Cross, 100f, 5f, 0f, resolveSec);
            }
        }
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == (uint)TOPModule.Sid.MidGlitch)
            _activeGlitch = 1;
        else if (status.StatusId == (uint)TOPModule.Sid.RemoteGlitch)
            _activeGlitch = 2;
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId is (uint)TOPModule.TetherId.HWPrepLocalTether or (uint)TOPModule.TetherId.HWLocalTether)
        {
            if (source.IsPlayer || tether.TargetEntityId == 0UL)
            {
                _selfHasLocalTether = true;
                _selfHasRemoteTether = false;
                _selfTetherPartnerId = tether.TargetEntityId;
                _tetherEndSec = nowSec + 12f;
            }
        }
        else if (tether.TetherId is (uint)TOPModule.TetherId.HWPrepRemoteTether or (uint)TOPModule.TetherId.HWRemoteTether)
        {
            if (source.IsPlayer || tether.TargetEntityId == 0UL)
            {
                _selfHasRemoteTether = true;
                _selfHasLocalTether = false;
                _selfTetherPartnerId = tether.TargetEntityId;
                _tetherEndSec = nowSec + 12f;
            }
        }
    }

    /// <inheritdoc />
    public override void OnUntethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (source.IsPlayer)
        {
            _selfHasLocalTether = false;
            _selfHasRemoteTether = false;
            _selfTetherPartnerId = 0UL;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)TOPModule.Aid.Discharger)
            _sigmaKnockbackActive = false;
        else if (cast.ActionId is (uint)TOPModule.Aid.SwivelCannonR or (uint)TOPModule.Aid.SwivelCannonL)
            _swivelActive = false;
        else if (cast.ActionId is (uint)TOPModule.Aid.StorageViolation2 or (uint)TOPModule.Aid.StorageViolation1)
            _sigmaTowerCount = 0;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        var nowSec = world.NowSec;
        for (var i = _cloneCount - 1; i >= 0; i--)
        {
            if (nowSec > _clones[i].ResolveSec + 0.2f)
            {
                var rem = _cloneCount - i - 1;
                if (rem > 0)
                    Array.Copy(_clones, i + 1, _clones, i, rem);
                _clones[--_cloneCount] = default;
            }
        }

        if (_sigmaKnockbackActive && nowSec > _sigmaKnockbackEndSec + 0.15f)
            _sigmaKnockbackActive = false;
        if (_swivelActive && nowSec > _swivelEndSec + 0.15f)
            _swivelActive = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;
        var center = world.Arena.Shape != SdkArenaShape.Unbounded ? world.Arena.CenterXZ : new Vector2(100f, 100f);

        // 从跨阶段黑板读取全员 Dynamis 层数与 Near/Distant 状态，动态生成排位槽位（DynamicStackRank）。
        var packedStacks = Blackboard.GetInt64(TopDynamisTracker.KeyDynamisStacksPacked);
        var nearMask = Blackboard.GetBitMask(TopDynamisTracker.KeyHelloNearMask);
        var distantMask = Blackboard.GetBitMask(TopDynamisTracker.KeyHelloDistantMask);
        var hasDynamisState = packedStacks != 0L || !nearMask.IsEmpty || !distantMask.IsEmpty;

        if (hasDynamisState || _activeSubPhase > 0)
        {
            var strategy = Module.ActiveStrategy;
            var roleOrder = strategy.RolePriorityOrder;
            var isClockPriority = strategy.IsOption(TOPModule.OptP5SigmaTowers, "ClockPriority");
            var cwSign = strategy.PreferClockwise ? 1f : -1f;
            var slots = default(SdkSlotBuffer8);
            byte slotCount = 0;

            if (_sigmaTowerCount > 0)
            {
                // 按 p5.sigma_towers（SouthPriority 南向优先 vs ClockPriority 顺逆时针优先）对 Sigma 塔排序并标注 UptimeAffinity。
                Span<int> sorted = stackalloc int[6];
                Span<float> sortKeys = stackalloc float[6];
                var count = Math.Min(_sigmaTowerCount, 6);
                for (var i = 0; i < count; i++)
                {
                    sorted[i] = i;
                    var off = _sigmaTowers[i] - center;
                    if (isClockPriority)
                    {
                        var ang = MathF.Atan2(off.X, -off.Y) * cwSign;
                        if (ang < 0f)
                            ang += MathF.PI * 2f;
                        sortKeys[i] = ang;
                    }
                    else
                    {
                        // SouthPriority：最南 (+Z) 优先，其次按 X 从西到东。
                        sortKeys[i] = (-off.Y * 100f) + off.X;
                    }
                }

                for (var i = 1; i < count; i++)
                {
                    var ki = sorted[i];
                    var kv = sortKeys[i];
                    var j = i - 1;
                    while (j >= 0 && sortKeys[j] > kv)
                    {
                        sorted[j + 1] = sorted[j];
                        sortKeys[j + 1] = sortKeys[j];
                        j--;
                    }
                    sorted[j + 1] = ki;
                    sortKeys[j + 1] = kv;
                }

                for (var i = 0; i < count && slotCount < 8; i++)
                {
                    var towerPos = _sigmaTowers[sorted[i]];
                    var pref = roleOrder[i % roleOrder.Length];
                    var distFromCenter = Vector2.Distance(towerPos, center);
                    var affinity = pref is PartyPosition.MT or PartyPosition.ST or PartyPosition.D1 or PartyPosition.D2
                        ? SlotUptimeAffinity.MeleeMaxUptime
                        : (pref == PartyPosition.D3 || distFromCenter >= 15f
                            ? SlotUptimeAffinity.OuterBait
                            : SlotUptimeAffinity.CasterLowMove);
                    slots[slotCount] = new SdkSlotCandidate
                    {
                        SlotIndex = slotCount,
                        AnchorXZ = towerPos,
                        CoreRadiusYalms = 3f,
                        PairGroupId = (byte)(i + 1),
                        PreferredPosition = pref,
                        AllowedPositions = PartyPositionMask.All,
                        IsVitalSlot = true,
                        UptimeAffinity = affinity
                    };
                    slotCount++;
                }
            }
            else
            {
                // 按 Dynamis 层数高低 + Near/Distant 归属与策略职能序列映射 8 人站位锚点。
                for (var i = 0; i < 8; i++)
                {
                    var stacks = (byte)((packedStacks >> (i * 4)) & 0xF);
                    var isNear = nearMask.Has(i);
                    var isDist = distantMask.Has(i);
                    var angle = i * (MathF.PI * 0.25f) * cwSign;
                    var radius = isNear ? 10f : (isDist ? 18f : (stacks >= 2 ? 15f : 12f));
                    var pref = roleOrder[i];
                    var affinity = isDist
                        ? SlotUptimeAffinity.OuterBait
                        : (isNear || radius <= 12f ? SlotUptimeAffinity.MeleeMaxUptime : SlotUptimeAffinity.CasterLowMove);
                    slots[i] = new SdkSlotCandidate
                    {
                        SlotIndex = (byte)i,
                        AnchorXZ = center + (SdkMath.DirectionFromFacing(angle) * radius),
                        CoreRadiusYalms = 1.8f,
                        PairGroupId = stacks,
                        PreferredPosition = pref,
                        AllowedPositions = PartyPositionMask.All,
                        IsVitalSlot = true,
                        UptimeAffinity = affinity
                    };
                }
                slotCount = 8;
            }

            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = _activeSubPhase switch
                {
                    1 => (uint)TOPModule.Aid.RunMiDeltaVersion,
                    2 => (uint)TOPModule.Aid.RunMiSigmaVersion,
                    _ => (uint)TOPModule.Aid.RunMiOmegaVersion
                },
                StageIndex = (byte)Math.Max(0, _activeSubPhase - 1),
                Mode = SdkSlotAssignmentMode.DynamicStackRank,
                SlotCount = slotCount,
                Slots = slots,
                ResolveAtSec = nowSec + 6f,
                AllowedPartyMask = PartyBitMask.All8
            });
        }

        // 近远线距离带（Delta Local/Remote 或 Sigma Mid/Remote Glitch）。
        if (_selfHasLocalTether || _selfHasRemoteTether || _activeGlitch != 0)
        {
            var partnerPos = center;
            if (_selfTetherPartnerId != 0UL && world.TryFindActor(_selfTetherPartnerId, out var p))
                partnerPos = p.PosXZ;

            var isRemote = _selfHasRemoteTether || _activeGlitch == 2;
            sink.SubmitCoupledBand(new SdkCoupledBandSpec
            {
                RuleId = isRemote ? (uint)TOPModule.TetherId.HWRemoteTether : (uint)TOPModule.TetherId.HWLocalTether,
                Kind = SdkCoupledBandKind.PairDistanceBand,
                PartnerEntityId = _selfTetherPartnerId,
                AnchorXZ = partnerPos,
                MinDistanceYalms = _activeGlitch == 1 ? 20f : (isRemote ? 35f : 0f),
                MaxDistanceYalms = _activeGlitch == 1 ? 26f : (isRemote ? 0f : 8f),
                StartSec = nowSec,
                EndSec = _tetherEndSec > nowSec ? _tetherEndSec : nowSec + 6f,
                Weight = 10f
            });
        }

        // Sigma Discharger 击退逆像。
        if (_sigmaKnockbackActive)
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = SdkKinematicsKind.Knockback,
                OriginXZ = center,
                DistanceYalms = 13f,
                StartSec = nowSec,
                EndSec = _sigmaKnockbackEndSec,
                IsRadial = true,
                ImmuneCanNegate = true,
                TargetPartyMask = PartyBitMask.All8
            });
        }

        // Delta Swivel Cannon 210° 扇形。
        if (_swivelActive)
        {
            sink.SubmitHazard(SdkHazardSpec.Cone(
                _swivelOriginXZ,
                _swivelFacingRad,
                60f,
                105f * (MathF.PI / 180f),
                nowSec,
                _swivelEndSec,
                id: (uint)TOPModule.Aid.SwivelCannonR,
                dangerWeight: 4f));
        }

        // Omega / Sigma 分身安全区投影观测（CloneProjectionRule）。
        for (var i = 0; i < _cloneCount; i++)
        {
            ref readonly var c = ref _clones[i];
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
                Id = (uint)(0x7B9B00 + i),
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
                DangerWeight = 3.5f
            });
        }
    }

    private void AddCloneProj(
        ulong cloneId,
        Vector2 originXZ,
        float facingRad,
        SdkHazardShape shape,
        float p1,
        float p2,
        float p3,
        float resolveSec)
    {
        if (_cloneCount >= MaxCloneAoes)
            return;

        _clones[_cloneCount++] = new CloneProj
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
}

/// <summary>
/// TOP P6 阿尔法欧米茄（Alpha Omega）综合组件：
/// 覆盖宇宙记忆 / 魔法数团伤、宇宙箭（<see cref="SdkTrailingWaveSpec"/> 穿尾矩形）、宇宙俯冲（双坦最近 + 6 人最远分摊）、无限波动炮地火与宇宙流星转火。
/// </summary>
internal sealed class TopP6AlphaOmegaComponent : EncounterComponent
{
    private const int MaxArrowLines = 8;

    private struct ArrowLine
    {
        public Vector2 NextOriginXZ;
        public float FacingRad;
        public Vector2 AdvanceDirXZ;
        public float NextHitSec;
        public float HalfWidth;
        public int StepsLeft;
        public float LastConfirmedSec;
    }

    private readonly ArrowLine[] _arrows = new ArrowLine[MaxArrowLines];
    private int _arrowCount;
    private bool _cosmoDiveActive;
    private Vector2 _cosmoDiveOriginXZ;
    private float _cosmoDiveEndSec;
    private bool _meteorFlaresActive;
    private PartyBitMask _flareTargets;
    private float _meteorFlaresEndSec;

    /// <summary>构造 TOP P6 阿尔法欧米茄组件。</summary>
    public TopP6AlphaOmegaComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_arrows, 0, _arrows.Length);
        _arrowCount = 0;
        _cosmoDiveActive = false;
        _cosmoDiveEndSec = 0f;
        _meteorFlaresActive = false;
        _flareTargets = PartyBitMask.Empty;
        _meteorFlaresEndSec = 0f;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        var endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 6f;
        switch (cast.ActionId)
        {
            case (uint)TOPModule.Aid.CosmoArrowFirst:
                var center = new Vector2(100f, 100f);
                var off = caster.PosXZ - center;
                var absX = MathF.Abs(off.X);
                var absZ = MathF.Abs(off.Y);
                if (absX < 5f)
                {
                    AddArrow(caster.PosXZ, cast.RotationRad, new Vector2(1f, 0f), endSec, 4);
                    AddArrow(caster.PosXZ, cast.RotationRad, new Vector2(-1f, 0f), endSec, 4);
                }
                else if (absZ < 5f)
                {
                    AddArrow(caster.PosXZ, cast.RotationRad, new Vector2(0f, 1f), endSec, 4);
                    AddArrow(caster.PosXZ, cast.RotationRad, new Vector2(0f, -1f), endSec, 4);
                }
                else if (absX < 18f)
                {
                    AddArrow(caster.PosXZ, cast.RotationRad, new Vector2(off.X < 0f ? 1f : -1f, 0f), endSec, 7);
                }
                else
                {
                    AddArrow(caster.PosXZ, cast.RotationRad, new Vector2(0f, off.Y < 0f ? 1f : -1f), endSec, 7);
                }
                break;

            case (uint)TOPModule.Aid.CosmoDive:
                _cosmoDiveActive = true;
                _cosmoDiveOriginXZ = caster.PosXZ;
                _cosmoDiveEndSec = endSec + 2.5f;
                break;
        }
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (iconId == (uint)TOPModule.IconId.OptimizedMeteor)
        {
            _meteorFlaresActive = true;
            _meteorFlaresEndSec = nowSec + 8.1f;
            var slot = actor.PartySlot >= 0 ? actor.PartySlot : (actor.IsPlayer ? 0 : -1);
            if ((uint)slot < 8u)
                _flareTargets = _flareTargets.With(slot);
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)TOPModule.Aid.CosmoArrowFirst or (uint)TOPModule.Aid.CosmoArrowRest)
        {
            var stepDist = cast.ActionId == (uint)TOPModule.Aid.CosmoArrowFirst ? 7.5f : 5f;
            for (var i = _arrowCount - 1; i >= 0; i--)
            {
                if (Vector2.DistanceSquared(_arrows[i].NextOriginXZ, caster.PosXZ) <= 4f)
                {
                    _arrows[i].NextOriginXZ += _arrows[i].AdvanceDirXZ * stepDist;
                    _arrows[i].HalfWidth = 2.5f;
                    _arrows[i].NextHitSec = nowSec + 2f;
                    _arrows[i].LastConfirmedSec = nowSec;
                    _arrows[i].StepsLeft--;
                    if (_arrows[i].StepsLeft <= 0)
                        RemoveArrowAt(i);
                }
            }
        }
        else if (cast.ActionId is (uint)TOPModule.Aid.CosmoDiveTankbuster or (uint)TOPModule.Aid.CosmoDiveStack)
        {
            _cosmoDiveActive = false;
        }
        else if (cast.ActionId is (uint)TOPModule.Aid.CosmoMeteorFlare or (uint)TOPModule.Aid.CosmoMeteorStack)
        {
            _meteorFlaresActive = false;
            _flareTargets = PartyBitMask.Empty;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        var nowSec = world.NowSec;
        for (var i = _arrowCount - 1; i >= 0; i--)
        {
            if (nowSec > _arrows[i].NextHitSec + 0.35f)
            {
                _arrows[i].NextOriginXZ += _arrows[i].AdvanceDirXZ * 5f;
                _arrows[i].HalfWidth = 2.5f;
                _arrows[i].NextHitSec += 2f;
                _arrows[i].StepsLeft--;
                if (_arrows[i].StepsLeft <= 0)
                    RemoveArrowAt(i);
            }
        }

        if (_cosmoDiveActive && nowSec > _cosmoDiveEndSec + 0.2f)
            _cosmoDiveActive = false;
        if (_meteorFlaresActive && nowSec > _meteorFlaresEndSec + 0.2f)
            _meteorFlaresActive = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var nowSec = world.NowSec;

        for (var i = 0; i < _arrowCount; i++)
        {
            ref readonly var a = ref _arrows[i];
            sink.SubmitHazard(SdkHazardSpec.Rect(
                a.NextOriginXZ,
                a.FacingRad,
                100f,
                a.HalfWidth,
                MathF.Max(nowSec, a.NextHitSec - 2f),
                a.NextHitSec,
                id: (uint)(0x7BA300 + i),
                dangerWeight: 4f));

            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = (uint)(0x7BA300 + i),
                OriginXZ = a.NextOriginXZ,
                DirectionXZ = a.AdvanceDirXZ,
                RadiusYalms = a.HalfWidth,
                StepDistanceYalms = 5f,
                IntervalSec = 2f,
                FirstHitAtSec = a.NextHitSec,
                RemainingSteps = a.StepsLeft,
                ActionEffectConfirmedAtSec = a.LastConfirmedSec
            });
        }

        if (_cosmoDiveActive)
        {
            var isTank = world.Player.Role == JobRole.Tank;
            sink.SubmitCoupledBand(new SdkCoupledBandSpec
            {
                RuleId = (uint)TOPModule.Aid.CosmoDive,
                Kind = SdkCoupledBandKind.ExtremumBait,
                AnchorXZ = _cosmoDiveOriginXZ,
                MinDistanceYalms = isTank ? 0f : 14f,
                MaxDistanceYalms = isTank ? 6f : 0f,
                StartSec = nowSec,
                EndSec = _cosmoDiveEndSec,
                Weight = 9f
            });
        }

        if (_meteorFlaresActive && !_flareTargets.IsEmpty)
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = (uint)TOPModule.Aid.CosmoMeteorFlare,
                StatusId = (uint)TOPModule.IconId.OptimizedMeteor,
                AffectedPartyMask = _flareTargets,
                RadiusYalms = 20f,
                ResolveAtSec = _meteorFlaresEndSec,
                RequiresSpread = true
            });
        }
    }

    private void AddArrow(Vector2 originXZ, float facingRad, Vector2 advanceDir, float firstHitSec, int steps)
    {
        if (_arrowCount >= MaxArrowLines)
            return;

        _arrows[_arrowCount++] = new ArrowLine
        {
            NextOriginXZ = originXZ,
            FacingRad = facingRad,
            AdvanceDirXZ = advanceDir,
            NextHitSec = firstHitSec,
            HalfWidth = 5f,
            StepsLeft = steps,
            LastConfirmedSec = 0f
        };
    }

    private void RemoveArrowAt(int index)
    {
        var rem = _arrowCount - index - 1;
        if (rem > 0)
            Array.Copy(_arrows, index + 1, _arrows, index, rem);
        _arrows[--_arrowCount] = default;
    }
}
