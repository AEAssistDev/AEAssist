using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// 绝巴哈跨阶段黑球追踪组件（<see cref="KeepOnPhaseChange"/> 为 true）：
/// 统一处理 P1、P3 连击三重奏与 P4 双体的黑球点名与拘束器接球，动态从黑板读取 P1 实测拘束器坐标，零堆分配。
/// </summary>
internal sealed class UcobHatchTracker : EncounterComponent
{
    /// <summary>黑球阶段模式。</summary>
    public enum HatchPhaseMode : byte
    {
        /// <summary>P1 双塔尼亚单波黑球。</summary>
        P1 = 0,
        /// <summary>P3 连击三重奏双波 6 球拦截。</summary>
        Tenstrike = 1,
        /// <summary>P4 双体按近战/远敏分拘束器。</summary>
        Adds = 2
    }

    private readonly ulong[] _orbIds = new ulong[8];
    private readonly Vector2[] _orbPositions = new Vector2[8];
    private int _orbCount;
    private PartyBitMask _targetMask;
    private float _targetDeadlineSec;

    /// <summary>构造黑球追踪组件。</summary>
    public UcobHatchTracker(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override bool KeepOnPhaseChange => true;

    /// <summary>当前黑球追踪是否启用。</summary>
    public bool Active { get; set; } = true;

    /// <summary>当前所处阶段模式。</summary>
    public HatchPhaseMode Mode { get; set; } = HatchPhaseMode.P1;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_orbIds, 0, _orbCount);
        Array.Clear(_orbPositions, 0, _orbCount);
        _orbCount = 0;
        _targetMask = PartyBitMask.Empty;
        _targetDeadlineSec = 0f;
        Active = true;
        Mode = HatchPhaseMode.P1;
    }

    /// <inheritdoc />
    public override void OnPhaseChanged(string oldPhaseId, string newPhaseId)
    {
        _targetMask = PartyBitMask.Empty;
        _orbCount = 0;
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (!Active || iconId != (uint)UCOBModule.IconId.Generate)
            return;

        var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
        _targetMask = _targetMask.With(slot);
        _targetDeadlineSec = nowSec + 5.5f;
        Blackboard.SetBitMask("ucob_hatch_targets", _targetMask);
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId != (uint)UCOBModule.Oid.Oviform || _orbCount >= _orbIds.Length)
            return;

        _orbIds[_orbCount] = actor.EntityId;
        _orbPositions[_orbCount] = actor.PosXZ;
        _orbCount++;
        if (_targetDeadlineSec < nowSec)
            _targetDeadlineSec = nowSec + 5.0f;
    }

    /// <inheritdoc />
    public override void OnActorDestroyed(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId != (uint)UCOBModule.Oid.Oviform)
            return;
        RemoveOrb(actor.EntityId);
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != (uint)UCOBModule.Aid.Hatch)
            return;

        RemoveOrb(caster.EntityId);
        if (_orbCount == 0)
            _targetMask = PartyBitMask.Empty;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (!Active)
            return;

        for (var i = 0; i < _orbCount; i++)
        {
            if (world.TryFindActor(_orbIds[i], out var orb))
                _orbPositions[i] = orb.PosXZ;
        }

        if (_orbCount == 0 && world.NowSec > _targetDeadlineSec + 0.5f)
            _targetMask = PartyBitMask.Empty;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!Active || (_targetMask.IsEmpty && _orbCount == 0))
            return;

        var links = default(SpatialMarkerBuffer8);
        var linkCount = Blackboard.GetSpatialsByTag(UCOBModule.NeurolinkTag, links);
        if (linkCount == 0)
            return;

        var selfSlot = world.PlayerSlot >= 0 ? world.PlayerSlot : 0;
        var isTarget = _targetMask.Has(selfSlot);

        // 根据 p1.neurolink_layout 与 Boss 位置提交带 SlotUptimeAffinity 的拘束器接球槽位。
        var bossPos = world.HasPrimaryBoss ? world.PrimaryBoss.PosXZ : Vector2.Zero;
        var isEdgeLine = Module.ActiveStrategy.IsOption(UCOBModule.OptP1NeurolinkLayout, "EdgeLine");
        var hatchSlots = default(SdkSlotBuffer8);
        var slotCount = Math.Min(linkCount, 3);
        var closestIdx = 0;
        var farthestIdx = 0;
        var closestDistSq = float.MaxValue;
        var farthestDistSq = -1f;
        for (var i = 0; i < slotCount; i++)
        {
            var dSq = Vector2.DistanceSquared(links[i].PosXZ, bossPos);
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

        for (var i = 0; i < slotCount; i++)
        {
            var affinity = i == closestIdx
                ? SlotUptimeAffinity.MeleeMaxUptime
                : (i == farthestIdx && slotCount >= 3 ? SlotUptimeAffinity.OuterBait : SlotUptimeAffinity.CasterLowMove);
            var preferred = isEdgeLine
                ? (i == 0 ? PartyPosition.D1 : (i == 1 ? PartyPosition.D4 : PartyPosition.D3))
                : (i == closestIdx ? PartyPosition.D1 : (i == farthestIdx ? PartyPosition.D3 : PartyPosition.D4));
            hatchSlots[i] = new SdkSlotCandidate
            {
                SlotIndex = (byte)i,
                AnchorXZ = links[i].PosXZ,
                CoreRadiusYalms = 1.8f,
                PreferredPosition = preferred,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true,
                UptimeAffinity = affinity
            };
        }

        sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
        {
            RuleId = (uint)UCOBModule.Aid.Hatch,
            StageIndex = (byte)Mode,
            Mode = SdkSlotAssignmentMode.PriorityQueue,
            SlotCount = (byte)slotCount,
            Slots = hatchSlots,
            ResolveAtSec = _targetDeadlineSec > world.NowSec ? _targetDeadlineSec : world.NowSec + 4f,
            AllowedPartyMask = _targetMask.IsEmpty ? PartyBitMask.All8 : _targetMask
        });

        if (isTarget)
        {
            var chosenIdx = SelectNeurolinkIndex(in world, links, linkCount, selfSlot, isEdgeLine);
            var targetPos = links[chosenIdx].PosXZ;
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.SoakDisk,
                TargetXZ = targetPos,
                RadiusYalms = 1.8f,
                Weight = 12f,
                StartSec = world.NowSec,
                EndSec = _targetDeadlineSec > world.NowSec ? _targetDeadlineSec : world.NowSec + 4f,
                DeadbandYalms = 0.25f,
                IsMandatory = true
            });
        }
        else
        {
            for (var i = 0; i < _orbCount; i++)
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    _orbPositions[i],
                    3.0f,
                    world.NowSec,
                    world.NowSec + 2.5f,
                    SdkHazardCertainty.DeterministicStatic,
                    _orbIds[i],
                    id: 99030u + (uint)i,
                    dangerWeight: 2.5f));
            }

            for (var i = 0; i < linkCount; i++)
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    links[i].PosXZ,
                    Mode == HatchPhaseMode.Tenstrike ? 8.0f : 2.5f,
                    world.NowSec,
                    _targetDeadlineSec > world.NowSec ? _targetDeadlineSec : world.NowSec + 3f,
                    id: 99040u + (uint)i,
                    dangerWeight: 2.0f));
            }
        }
    }

    private int SelectNeurolinkIndex(in EncounterWorldView world, SpatialMarkerBuffer8 links, int count, int selfSlot, bool isEdgeLine)
    {
        if (count <= 1)
            return 0;

        if (Mode == HatchPhaseMode.Tenstrike)
        {
            var bestIdx = 0;
            var bestDistSq = float.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var dSq = Vector2.DistanceSquared(world.Player.PosXZ, links[i].PosXZ);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        var selfPos = world.GetPartyPosition(selfSlot);
        if (selfPos == PartyPosition.None)
            selfPos = world.Player.PartyPosition;

        if (Mode == HatchPhaseMode.Adds && count >= 3)
        {
            if (isEdgeLine)
            {
                return selfPos switch
                {
                    PartyPosition.D1 or PartyPosition.MT => 0,
                    PartyPosition.D2 or PartyPosition.ST => 1,
                    _ => 2
                };
            }

            return selfPos switch
            {
                PartyPosition.D1 => 0,
                PartyPosition.D2 => 1,
                _ => 2
            };
        }

        if (isEdgeLine && count >= 2)
        {
            return selfPos is PartyPosition.D3 or PartyPosition.D4 or PartyPosition.H1 or PartyPosition.H2
                ? count - 1
                : 0;
        }

        return selfSlot % count;
    }

    private void RemoveOrb(ulong entityId)
    {
        for (var i = _orbCount - 1; i >= 0; i--)
        {
            if (_orbIds[i] != entityId)
                continue;

            var rem = _orbCount - i - 1;
            if (rem > 0)
            {
                Array.Copy(_orbIds, i + 1, _orbIds, i, rem);
                Array.Copy(_orbPositions, i + 1, _orbPositions, i, rem);
            }
            _orbCount--;
            _orbIds[_orbCount] = 0UL;
            _orbPositions[_orbCount] = Vector2.Zero;
        }
    }
}

/// <summary>
/// 绝巴哈跨阶段旋风追踪组件（<see cref="KeepOnPhaseChange"/> 为 true）：
/// 监听双塔尼亚 <c>Twister</c> 与 <c>TwistingDive</c> 并在咏唱结束瞬间快照小队位置，叠加实体旋风避让，零堆分配。
/// </summary>
internal sealed class UcobTwisterTracker : EncounterComponent
{
    private readonly Vector2[] _positions = new Vector2[16];
    private readonly float[] _expiresAt = new float[16];
    private int _count;
    private bool _snapshotArmed;
    private float _castEndSec;

    /// <summary>构造旋风追踪组件。</summary>
    public UcobTwisterTracker(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override bool KeepOnPhaseChange => true;

    /// <inheritdoc />
    public override void Reset()
    {
        _count = 0;
        _snapshotArmed = false;
        _castEndSec = 0f;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)UCOBModule.Aid.Twister or (uint)UCOBModule.Aid.TwistingDive)
        {
            _snapshotArmed = true;
            _castEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 2.0f;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)UCOBModule.Aid.Twister or (uint)UCOBModule.Aid.TwistingDive)
            _castEndSec = nowSec;
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId == (uint)UCOBModule.Oid.VoidzoneTwister)
            AddTwister(actor.PosXZ, nowSec + 6.0f);
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_snapshotArmed && world.NowSec >= _castEndSec - 0.1f)
        {
            _snapshotArmed = false;
            var expire = world.NowSec + 5.5f;
            for (var i = 0; i < world.Party.Length; i++)
            {
                if (!world.Party[i].IsDead)
                    AddTwister(world.Party[i].PosXZ, expire);
            }
            if (world.Party.Length == 0)
                AddTwister(world.Player.PosXZ, expire);
        }

        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec >= _expiresAt[i])
            {
                var rem = _count - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_positions, i + 1, _positions, i, rem);
                    Array.Copy(_expiresAt, i + 1, _expiresAt, i, rem);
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
            sink.SubmitHazard(SdkHazardSpec.Circle(
                _positions[i],
                2.0f,
                world.NowSec,
                _expiresAt[i],
                id: 98980u + (uint)i,
                dangerWeight: 5.0f));
        }
    }

    private void AddTwister(Vector2 posXZ, float expireSec)
    {
        if (_count >= _positions.Length)
            return;
        _positions[_count] = posXZ;
        _expiresAt[_count] = expireSec;
        _count++;
    }
}

/// <summary>
/// 绝巴哈跨阶段奈尔台词状态机（<see cref="KeepOnPhaseChange"/> 为 true）：
/// 监听全部 14 条 <c>NpcYell</c> 并写入黑板通道 0（<see cref="UCOBModule.QuoteSequenceLane"/>），
/// 实时展开 2 段 / 3 段组合技（钢铁/月环/分摊/分散/陨石流/达拉加布俯冲），下发多阶段危险原语与穿尾规约。
/// </summary>
internal sealed class UcobNaelQuoteTracker : EncounterComponent
{
    private const byte StepChariot = 1;
    private const byte StepDynamo = 2;
    private const byte StepBeam = 3;
    private const byte StepRavenDive = 4;
    private const byte StepMeteorStream = 5;
    private const byte StepDalamudDive = 6;

    private ulong _naelEntityId;
    private Vector2 _naelPosXZ;
    private float _nextActivationSec;

    /// <summary>构造奈尔台词追踪组件。</summary>
    public UcobNaelQuoteTracker(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override bool KeepOnPhaseChange => true;

    /// <inheritdoc />
    public override void Reset()
    {
        _naelEntityId = 0UL;
        _naelPosXZ = Vector2.Zero;
        _nextActivationSec = 0f;
    }

    /// <inheritdoc />
    public override void OnActorNpcYell(in EncounterActor actor, ushort yellId, float nowSec)
    {
        Span<byte> seq = stackalloc byte[3];
        var len = DecodeQuote(yellId, seq);
        if (len == 0)
            return;

        _naelEntityId = actor.EntityId;
        _naelPosXZ = actor.PosXZ;
        _nextActivationSec = nowSec + 5.1f;

        Blackboard.ClearSequence(UCOBModule.QuoteSequenceLane);
        for (var i = 0; i < len; i++)
            Blackboard.PushSequenceByte(UCOBModule.QuoteSequenceLane, seq[i]);
        Blackboard.SetInt64(UCOBModule.LastQuoteYellKey, yellId);
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (!Blackboard.TryPeekSequenceByte(UCOBModule.QuoteSequenceLane, out var head))
            return;

        var expectedAid = StepToAid(head);
        if (expectedAid != 0u && cast.ActionId == expectedAid)
        {
            Blackboard.TryPopSequenceByte(UCOBModule.QuoteSequenceLane, out _);
            _nextActivationSec = nowSec + 3.1f;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_naelEntityId != 0UL && world.TryFindActor(_naelEntityId, out var nael))
            _naelPosXZ = nael.PosXZ;
        else if (UCOBModule.TryFindByOid(in world, UCOBModule.Oid.NaelDeusDarnus, out var found))
        {
            _naelEntityId = found.EntityId;
            _naelPosXZ = found.PosXZ;
        }

        if (Blackboard.GetSequenceLength(UCOBModule.QuoteSequenceLane) > 0
            && _nextActivationSec > 0f
            && world.NowSec > _nextActivationSec + 0.35f)
        {
            Blackboard.TryPopSequenceByte(UCOBModule.QuoteSequenceLane, out _);
            _nextActivationSec += 3.1f;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var seq = Blackboard.GetSequenceSpan(UCOBModule.QuoteSequenceLane);
        if (seq.IsEmpty)
            return;

        var origin = _naelPosXZ;
        // 仅向求解器发射当前段（seq[0]）危险原语，避免月环+钢铁互斥叠加遮盖全场安全区；
        // 后续段次由下方 TrailingWaveSpec 与队列弹出后无缝衔接。
        var step = seq[0];
        var hitSec = _nextActivationSec;
        var startSec = world.NowSec;

        switch (step)
        {
            case StepChariot:
                sink.SubmitHazard(SdkHazardSpec.Circle(origin, 8.55f, startSec, hitSec, id: 99150u, dangerWeight: 3.0f));
                break;

            case StepDynamo:
                sink.SubmitHazard(SdkHazardSpec.Donut(origin, 6.0f, 22.0f, startSec, hitSec, id: 99160u, dangerWeight: 3.0f));
                sink.SubmitGoal(new SdkGoalSpec
                {
                    Kind = SdkGoalKind.SoakDisk,
                    TargetXZ = origin,
                    RadiusYalms = 4.5f,
                    Weight = 5.0f,
                    StartSec = startSec,
                    EndSec = hitSec,
                    IsMandatory = false
                });
                break;

            case StepBeam:
                sink.SubmitGoal(new SdkGoalSpec
                {
                    Kind = SdkGoalKind.SoakDisk,
                    TargetXZ = origin,
                    RadiusYalms = 3.5f,
                    Weight = 9.0f,
                    StartSec = startSec,
                    EndSec = hitSec,
                    IsMandatory = true
                });
                sink.SubmitDebuffWave(new SdkDebuffWaveSpec
                {
                    WaveId = 99170u,
                    AffectedPartyMask = PartyBitMask.All8,
                    TargetXZ = origin,
                    RadiusYalms = 4.0f,
                    ResolveAtSec = hitSec,
                    RequiresStack = true
                });
                break;

            case StepRavenDive:
            case StepMeteorStream:
            {
                var spreadRadius = step == StepRavenDive ? 3.5f : 4.5f;
                for (var p = 0; p < world.Party.Length; p++)
                {
                    var ally = world.Party[p];
                    if (ally.IsDead || ally.EntityId == world.Player.EntityId)
                        continue;
                    sink.SubmitHazard(SdkHazardSpec.Circle(
                        ally.PosXZ,
                        spreadRadius,
                        startSec,
                        hitSec,
                        SdkHazardCertainty.AllyOwnedDynamic,
                        ally.EntityId,
                        id: 99180u + (uint)p));
                }
                sink.SubmitDebuffWave(new SdkDebuffWaveSpec
                {
                    WaveId = step == StepRavenDive ? 99180u : 99200u,
                    AffectedPartyMask = PartyBitMask.All8,
                    RadiusYalms = spreadRadius,
                    ResolveAtSec = hitSec,
                    RequiresSpread = true
                });
                break;
            }

            case StepDalamudDive:
                sink.SubmitCombatHint(new SdkCombatHintSpec
                {
                    Kind = SdkCombatHintKind.Mitigation,
                    SourceEntityId = _naelEntityId,
                    ActionOrStatusId = (uint)UCOBModule.Aid.DalamudDive,
                    TriggerAtSec = hitSec,
                    Severity = 4,
                    HintCode = "ucob_dalamud_dive"
                });
                break;
        }

        // 若首段为钢铁且存在后续多段台词，下发穿尾提示供多阶段求解器提前预留位移（避免与月环安全内圈冲突）。
        if (seq.Length >= 2 && step == StepChariot)
        {
            var nextDir = SdkMath.NormalizeOrDefault(world.Player.PosXZ - origin, new Vector2(0f, 1f));
            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = 99155u,
                OriginXZ = origin,
                DirectionXZ = nextDir,
                RadiusYalms = 8.55f,
                StepDistanceYalms = 0.5f,
                IntervalSec = 3.1f,
                FirstHitAtSec = _nextActivationSec,
                RemainingSteps = seq.Length
            });
        }
    }

    private static int DecodeQuote(ushort yellId, Span<byte> dst)
    {
        switch ((UCOBModule.NpcYellId)yellId)
        {
            case UCOBModule.NpcYellId.DynamoChariot:
                dst[0] = StepDynamo; dst[1] = StepChariot; return 2;
            case UCOBModule.NpcYellId.DynamoBeam:
                dst[0] = StepDynamo; dst[1] = StepBeam; return 2;
            case UCOBModule.NpcYellId.BeamChariot:
                dst[0] = StepBeam; dst[1] = StepChariot; return 2;
            case UCOBModule.NpcYellId.BeamDynamo:
                dst[0] = StepBeam; dst[1] = StepDynamo; return 2;
            case UCOBModule.NpcYellId.DiveChariot:
                dst[0] = StepRavenDive; dst[1] = StepChariot; return 2;
            case UCOBModule.NpcYellId.DiveDynamo:
                dst[0] = StepRavenDive; dst[1] = StepDynamo; return 2;
            case UCOBModule.NpcYellId.StreamDalamud:
                dst[0] = StepMeteorStream; dst[1] = StepDalamudDive; return 2;
            case UCOBModule.NpcYellId.DalamudBeam:
                dst[0] = StepDalamudDive; dst[1] = StepBeam; return 2;
            case UCOBModule.NpcYellId.DiveDynamoStream:
                dst[0] = StepRavenDive; dst[1] = StepDynamo; dst[2] = StepMeteorStream; return 3;
            case UCOBModule.NpcYellId.DynamoDiveStream:
                dst[0] = StepDynamo; dst[1] = StepRavenDive; dst[2] = StepMeteorStream; return 3;
            case UCOBModule.NpcYellId.ChariotBeamDive:
                dst[0] = StepChariot; dst[1] = StepBeam; dst[2] = StepRavenDive; return 3;
            case UCOBModule.NpcYellId.ChariotDiveBeam:
                dst[0] = StepChariot; dst[1] = StepRavenDive; dst[2] = StepBeam; return 3;
            case UCOBModule.NpcYellId.DynamoDiveBeam:
                dst[0] = StepDynamo; dst[1] = StepRavenDive; dst[2] = StepBeam; return 3;
            case UCOBModule.NpcYellId.DynamoChariotDive:
                dst[0] = StepDynamo; dst[1] = StepChariot; dst[2] = StepRavenDive; return 3;
            default:
                return 0;
        }
    }

    private static uint StepToAid(byte step) => step switch
    {
        StepChariot => (uint)UCOBModule.Aid.IronChariot,
        StepDynamo => (uint)UCOBModule.Aid.LunarDynamo,
        StepBeam => (uint)UCOBModule.Aid.ThermionicBeam,
        StepRavenDive => (uint)UCOBModule.Aid.RavenDive,
        StepMeteorStream => (uint)UCOBModule.Aid.MeteorStream,
        StepDalamudDive => (uint)UCOBModule.Aid.DalamudDive,
        _ => 0u
    };
}

/// <summary>
/// P1/P4 液体地狱 5 连炎池组件：同时追踪已落地的 6y 炎池与后续穿尾连点。
/// </summary>
internal sealed class UcobLiquidHellComponent : EncounterComponent
{
    private readonly Vector2[] _puddles = new Vector2[16];
    private readonly float[] _expiresAt = new float[16];
    private int _count;
    private int _waveCasts;
    private Vector2 _lastDropXZ;
    private float _lastDropSec;

    /// <summary>构造液体地狱组件。</summary>
    public UcobLiquidHellComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _count = 0;
        _waveCasts = 0;
        _lastDropXZ = Vector2.Zero;
        _lastDropSec = 0f;
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId == (uint)UCOBModule.Oid.VoidzoneLiquidHell)
            AddPuddle(actor.PosXZ, nowSec + 25f);
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != (uint)UCOBModule.Aid.LiquidHell)
            return;

        var pos = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
        AddPuddle(pos, nowSec + 25f);
        if (nowSec - _lastDropSec > 4f)
            _waveCasts = 0;
        _waveCasts++;
        _lastDropXZ = pos;
        _lastDropSec = nowSec;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec >= _expiresAt[i])
            {
                var rem = _count - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_puddles, i + 1, _puddles, i, rem);
                    Array.Copy(_expiresAt, i + 1, _expiresAt, i, rem);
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
            sink.SubmitHazard(SdkHazardSpec.Circle(
                _puddles[i],
                6.0f,
                world.NowSec,
                _expiresAt[i],
                id: 99010u + (uint)i,
                dangerWeight: 2.0f));
        }

        if (_waveCasts > 0 && _waveCasts < 5 && world.NowSec - _lastDropSec <= 2.0f)
        {
            var dir = SdkMath.NormalizeOrDefault(world.Player.PosXZ - _lastDropXZ, new Vector2(1f, 0f));
            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = 99019u,
                OriginXZ = _lastDropXZ,
                DirectionXZ = dir,
                RadiusYalms = 6.0f,
                StepDistanceYalms = 3.5f,
                IntervalSec = 1.2f,
                FirstHitAtSec = _lastDropSec + 1.2f,
                RemainingSteps = 5 - _waveCasts,
                ActionEffectConfirmedAtSec = _lastDropSec
            });
        }
    }

    private void AddPuddle(Vector2 posXZ, float expireSec)
    {
        for (var i = 0; i < _count; i++)
        {
            if (Vector2.DistanceSquared(_puddles[i], posXZ) <= 1.5f)
            {
                _expiresAt[i] = expireSec;
                return;
            }
        }
        if (_count < _puddles.Length)
        {
            _puddles[_count] = posXZ;
            _expiresAt[_count] = expireSec;
            _count++;
        }
    }
}

/// <summary>
/// P2 奈尔巴哈姆特宠爱组件：追踪冰火雷死宣（Firescorched / Icebitten / Thunderstruck / Doom）
/// 与光龙救赎之翼（WingsOfSalvation / VoidzoneSalvation 踩白圈净化），零堆分配。
/// </summary>
internal sealed class UcobP2BahamutsFavorComponent : EncounterComponent
{
    private readonly Vector2[] _cleansePuddles = new Vector2[4];
    private readonly ulong[] _cleanseIds = new ulong[4];
    private int _cleanseCount;

    private readonly Vector2[] _wingsCasts = new Vector2[4];
    private readonly float[] _wingsEndSec = new float[4];
    private int _wingsCount;

    private ulong _fireballTargetId;
    private float _fireballEndSec;
    private PartyBitMask _fireMask;
    private PartyBitMask _iceMask;
    private PartyBitMask _thunderMask;
    private float _thunderEndSec;

    /// <summary>构造 P2 宠爱冰火雷死宣组件。</summary>
    public UcobP2BahamutsFavorComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _cleanseCount = 0;
        _wingsCount = 0;
        _fireballTargetId = 0UL;
        _fireballEndSec = 0f;
        _fireMask = PartyBitMask.Empty;
        _iceMask = PartyBitMask.Empty;
        _thunderMask = PartyBitMask.Empty;
        _thunderEndSec = 0f;
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId == (uint)UCOBModule.TetherId.Fireball)
        {
            _fireballTargetId = tether.TargetEntityId;
            _fireballEndSec = nowSec + 5.1f;
        }
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
        switch (status.StatusId)
        {
            case (uint)UCOBModule.Sid.Firescorched:
                _fireMask = _fireMask.With(slot);
                break;
            case (uint)UCOBModule.Sid.Icebitten:
                _iceMask = _iceMask.With(slot);
                break;
            case (uint)UCOBModule.Sid.Thunderstruck:
                _thunderMask = _thunderMask.With(slot);
                _thunderEndSec = nowSec + MathF.Max(1.0f, status.RemainingSec);
                break;
        }
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
        switch (status.StatusId)
        {
            case (uint)UCOBModule.Sid.Firescorched:
                _fireMask = _fireMask.Without(slot);
                break;
            case (uint)UCOBModule.Sid.Icebitten:
                _iceMask = _iceMask.Without(slot);
                break;
            case (uint)UCOBModule.Sid.Thunderstruck:
                _thunderMask = _thunderMask.Without(slot);
                break;
        }
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)UCOBModule.Aid.WingsOfSalvation && _wingsCount < _wingsCasts.Length)
        {
            _wingsCasts[_wingsCount] = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
            _wingsEndSec[_wingsCount] = cast.EndSec > nowSec ? cast.EndSec : nowSec + 3.0f;
            _wingsCount++;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)UCOBModule.Aid.WingsOfSalvation && _wingsCount > 0)
            _wingsCount--;
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)UCOBModule.Aid.FireballP2)
            _fireballTargetId = 0UL;
        else if (cast.ActionId == (uint)UCOBModule.Aid.ChainLightningAOE)
            _thunderMask = PartyBitMask.Empty;
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId == (uint)UCOBModule.Oid.VoidzoneSalvation && _cleanseCount < _cleansePuddles.Length)
        {
            _cleanseIds[_cleanseCount] = actor.EntityId;
            _cleansePuddles[_cleanseCount] = actor.PosXZ;
            _cleanseCount++;
        }
    }

    /// <inheritdoc />
    public override void OnActorDestroyed(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId != (uint)UCOBModule.Oid.VoidzoneSalvation)
            return;

        for (var i = _cleanseCount - 1; i >= 0; i--)
        {
            if (_cleanseIds[i] == actor.EntityId)
            {
                var rem = _cleanseCount - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_cleanseIds, i + 1, _cleanseIds, i, rem);
                    Array.Copy(_cleansePuddles, i + 1, _cleansePuddles, i, rem);
                }
                _cleanseCount--;
            }
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_fireballTargetId != 0UL && world.NowSec > _fireballEndSec + 0.3f)
            _fireballTargetId = 0UL;

        for (var i = _wingsCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _wingsEndSec[i] + 0.2f)
            {
                var rem = _wingsCount - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_wingsCasts, i + 1, _wingsCasts, i, rem);
                    Array.Copy(_wingsEndSec, i + 1, _wingsEndSec, i, rem);
                }
                _wingsCount--;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _wingsCount; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(
                _wingsCasts[i],
                4.0f,
                world.NowSec,
                _wingsEndSec[i],
                id: 99300u + (uint)i));
        }

        // 链状闪电 5y 分散
        if (!_thunderMask.IsEmpty)
        {
            for (var i = 0; i < world.Party.Length; i++)
            {
                var m = world.Party[i];
                var slot = m.PartySlot >= 0 ? m.PartySlot : i;
                if (!_thunderMask.Has(slot) || m.EntityId == world.Player.EntityId)
                    continue;
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    m.PosXZ,
                    5.5f,
                    world.NowSec,
                    _thunderEndSec,
                    SdkHazardCertainty.AllyOwnedDynamic,
                    m.EntityId,
                    id: 99280u + (uint)i));
            }
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = 99280u,
                StatusId = (uint)UCOBModule.Sid.Thunderstruck,
                AffectedPartyMask = _thunderMask,
                RadiusYalms = 5.5f,
                ResolveAtSec = _thunderEndSec,
                RequiresSpread = true
            });
        }

        // 死亡宣告踩白圈净化
        var selfHasDoom = world.HasStatus(world.Player.EntityId, (uint)UCOBModule.Sid.Doom);
        if (_cleanseCount > 0)
        {
            if (selfHasDoom)
            {
                var bestIdx = 0;
                var bestDistSq = float.MaxValue;
                for (var i = 0; i < _cleanseCount; i++)
                {
                    var dSq = Vector2.DistanceSquared(world.Player.PosXZ, _cleansePuddles[i]);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestIdx = i;
                    }
                }
                sink.SubmitGoal(new SdkGoalSpec
                {
                    Kind = SdkGoalKind.SoakDisk,
                    TargetXZ = _cleansePuddles[bestIdx],
                    RadiusYalms = 1.2f,
                    Weight = 15.0f,
                    StartSec = world.NowSec,
                    EndSec = world.NowSec + 6.0f,
                    DeadbandYalms = 0.25f,
                    IsMandatory = true
                });
            }
            else
            {
                for (var i = 0; i < _cleanseCount; i++)
                {
                    sink.SubmitHazard(SdkHazardSpec.Circle(
                        _cleansePuddles[i],
                        1.2f,
                        world.NowSec,
                        world.NowSec + 6.0f,
                        id: 99290u + (uint)i,
                        dangerWeight: 2.0f));
                }
            }
        }

        // 火球连线分摊（已有火龙灼热 Debuff 禁入）
        if (_fireballTargetId != 0UL && world.TryFindActor(_fireballTargetId, out var fireTarget))
        {
            var selfSlot = world.PlayerSlot >= 0 ? world.PlayerSlot : 0;
            if (_fireMask.Has(selfSlot) && fireTarget.EntityId != world.Player.EntityId)
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    fireTarget.PosXZ,
                    4.5f,
                    world.NowSec,
                    _fireballEndSec,
                    SdkHazardCertainty.AllyOwnedDynamic,
                    fireTarget.EntityId,
                    id: 99250u));
            }
            else if (_iceMask.Has(selfSlot))
            {
                sink.SubmitGoal(new SdkGoalSpec
                {
                    Kind = SdkGoalKind.StackOnAlly,
                    TargetXZ = fireTarget.PosXZ,
                    RadiusYalms = 3.8f,
                    TargetEntityId = fireTarget.EntityId,
                    Weight = 8.0f,
                    StartSec = world.NowSec,
                    EndSec = _fireballEndSec,
                    IsMandatory = true
                });
            }
        }
    }
}

/// <summary>
/// P2 五龙俯冲（Cauterize 1–5）引导与直线危险区组件。
/// </summary>
internal sealed class UcobP2CauterizeComponent : EncounterComponent
{
    private static readonly Vector2[] StandardBaits =
    [
        new(18.149f, -9.531f),
        new(8.0f, 18.874f),
        new(-17.667f, 10.398f)
    ];

    private readonly Vector2[] _castOrigins = new Vector2[6];
    private readonly float[] _castFacings = new float[6];
    private readonly float[] _castEndSec = new float[6];
    private readonly ulong[] _castIds = new ulong[6];
    private int _castCount;

    private readonly int[] _baitOrderBySlot = new int[8];
    private int _baitsAssigned;
    private int _castsResolved;

    /// <summary>构造 P2 五龙俯冲组件。</summary>
    public UcobP2CauterizeComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _castCount = 0;
        Array.Clear(_baitOrderBySlot, 0, _baitOrderBySlot.Length);
        _baitsAssigned = 0;
        _castsResolved = 0;
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (iconId != (uint)UCOBModule.IconId.Cauterize)
            return;

        var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
        if ((uint)slot < 8u && _baitsAssigned < 3)
            _baitOrderBySlot[slot] = ++_baitsAssigned;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (!IsCauterizeAid(cast.ActionId) || _castCount >= _castOrigins.Length)
            return;

        _castIds[_castCount] = caster.EntityId;
        _castOrigins[_castCount] = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
        _castFacings[_castCount] = cast.RotationRad;
        _castEndSec[_castCount] = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4.0f;
        _castCount++;
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (!IsCauterizeAid(cast.ActionId))
            return;

        _castsResolved++;
        for (var i = _castCount - 1; i >= 0; i--)
        {
            if (_castIds[i] == caster.EntityId)
            {
                var rem = _castCount - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_castIds, i + 1, _castIds, i, rem);
                    Array.Copy(_castOrigins, i + 1, _castOrigins, i, rem);
                    Array.Copy(_castFacings, i + 1, _castFacings, i, rem);
                    Array.Copy(_castEndSec, i + 1, _castEndSec, i, rem);
                }
                _castCount--;
                break;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _castCount; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Rect(
                _castOrigins[i],
                _castFacings[i],
                52.0f,
                10.0f,
                world.NowSec,
                _castEndSec[i],
                ownerEntityId: _castIds[i],
                id: 99310u + (uint)i,
                dangerWeight: 4.0f));
        }

        var selfSlot = world.PlayerSlot >= 0 ? world.PlayerSlot : 0;
        var myOrder = (uint)selfSlot < 8u ? _baitOrderBySlot[selfSlot] : 0;
        var nextOrder = (_castCount + _castsResolved) switch
        {
            0 => 1,
            1 or 2 => 2,
            3 => 3,
            _ => 4
        };

        if (myOrder >= nextOrder && myOrder >= 1 && myOrder <= 3)
        {
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.PointAnchor,
                TargetXZ = StandardBaits[myOrder - 1],
                RadiusYalms = 1.0f,
                Weight = 11.0f,
                StartSec = world.NowSec,
                EndSec = world.NowSec + 5.0f,
                DeadbandYalms = 0.35f,
                IsMandatory = true
            });
        }

        if (_baitsAssigned > 0 && nextOrder <= 3)
        {
            var baitSlots = default(SdkSlotBuffer8);
            for (var i = 0; i < 3; i++)
            {
                baitSlots[i] = new SdkSlotCandidate
                {
                    SlotIndex = (byte)i,
                    AnchorXZ = StandardBaits[i],
                    CoreRadiusYalms = 1.2f,
                    PreferredPosition = i == 0 ? PartyPosition.D3 : (i == 1 ? PartyPosition.D4 : PartyPosition.H2),
                    AllowedPositions = PartyPositionMask.All,
                    IsVitalSlot = true,
                    UptimeAffinity = i == 0 ? SlotUptimeAffinity.OuterBait : SlotUptimeAffinity.RangedFlex
                };
            }

            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = (uint)UCOBModule.Aid.Cauterize1,
                StageIndex = (byte)(nextOrder - 1),
                Mode = SdkSlotAssignmentMode.PriorityQueue,
                SlotCount = 3,
                Slots = baitSlots,
                ResolveAtSec = world.NowSec + 5.0f,
                AllowedPartyMask = PartyBitMask.All8
            });
        }
    }

    private static bool IsCauterizeAid(uint aid) =>
        aid is (uint)UCOBModule.Aid.Cauterize1
            or (uint)UCOBModule.Aid.Cauterize2
            or (uint)UCOBModule.Aid.Cauterize3
            or (uint)UCOBModule.Aid.Cauterize4
            or (uint)UCOBModule.Aid.Cauterize5;
}

/// <summary>
/// P3 巴哈姆特俯冲与百万核爆黄圈支撑组件（进军/黑炎/灾厄/天地通用）。
/// </summary>
internal sealed class UcobP3DiveSupportComponent : EncounterComponent
{
    private readonly Vector2[] _origins = new Vector2[8];
    private readonly float[] _facings = new float[8];
    private readonly float[] _lengths = new float[8];
    private readonly float[] _halfWidths = new float[8];
    private readonly float[] _endSec = new float[8];
    private readonly ulong[] _casterIds = new ulong[8];
    private readonly bool[] _isCircle = new bool[8];
    private int _count;

    /// <summary>构造 P3 俯冲与黄圈支撑组件。</summary>
    public UcobP3DiveSupportComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset() => _count = 0;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (_count >= _origins.Length)
            return;

        switch (cast.ActionId)
        {
            case (uint)UCOBModule.Aid.MegaflareDive:
                AddRect(caster.EntityId, caster.PosXZ, cast.RotationRad, 64.2f, 6.0f, cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f);
                break;
            case (uint)UCOBModule.Aid.TwistingDive:
            case (uint)UCOBModule.Aid.LunarDive:
                AddRect(caster.EntityId, caster.PosXZ, cast.RotationRad, 63.96f, 4.0f, cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f);
                break;
            case (uint)UCOBModule.Aid.MegaflarePuddle:
                AddCircle(caster.EntityId, cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ, 6.0f, cast.EndSec > nowSec ? cast.EndSec : nowSec + 3f);
                break;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (_casterIds[i] == caster.EntityId)
                RemoveAt(i);
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec > _endSec[i] + 0.15f)
                RemoveAt(i);
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            if (_isCircle[i])
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(_origins[i], _lengths[i], world.NowSec, _endSec[i], ownerEntityId: _casterIds[i], id: 99530u + (uint)i));
            }
            else
            {
                sink.SubmitHazard(SdkHazardSpec.Rect(_origins[i], _facings[i], _lengths[i], _halfWidths[i], world.NowSec, _endSec[i], ownerEntityId: _casterIds[i], id: 99530u + (uint)i, dangerWeight: 4.0f));
            }
        }
    }

    private void AddRect(ulong id, Vector2 origin, float facing, float len, float halfWidth, float endSec)
    {
        _casterIds[_count] = id;
        _origins[_count] = origin;
        _facings[_count] = facing;
        _lengths[_count] = len;
        _halfWidths[_count] = halfWidth;
        _endSec[_count] = endSec;
        _isCircle[_count] = false;
        _count++;
    }

    private void AddCircle(ulong id, Vector2 origin, float radius, float endSec)
    {
        _casterIds[_count] = id;
        _origins[_count] = origin;
        _facings[_count] = 0f;
        _lengths[_count] = radius;
        _halfWidths[_count] = 0f;
        _endSec[_count] = endSec;
        _isCircle[_count] = true;
        _count++;
    }

    private void RemoveAt(int index)
    {
        var rem = _count - index - 1;
        if (rem > 0)
        {
            Array.Copy(_casterIds, index + 1, _casterIds, index, rem);
            Array.Copy(_origins, index + 1, _origins, index, rem);
            Array.Copy(_facings, index + 1, _facings, index, rem);
            Array.Copy(_lengths, index + 1, _lengths, index, rem);
            Array.Copy(_halfWidths, index + 1, _halfWidths, index, rem);
            Array.Copy(_endSec, index + 1, _endSec, index, rem);
            Array.Copy(_isCircle, index + 1, _isCircle, index, rem);
        }
        _count--;
    }
}

/// <summary>
/// P3 大地摇动（EarthShaker）90° 引导扇形与 4y 残留土池组件。
/// </summary>
internal sealed class UcobP3EarthShakerComponent : EncounterComponent
{
    private readonly ulong[] _targets = new ulong[4];
    private int _targetCount;
    private float _resolveSec;

    private readonly Vector2[] _voidzones = new Vector2[8];
    private readonly float[] _voidzoneExpireSec = new float[8];
    private int _voidzoneCount;

    /// <summary>构造 P3 大地摇动组件。</summary>
    public UcobP3EarthShakerComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _targetCount = 0;
        _resolveSec = 0f;
        _voidzoneCount = 0;
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (iconId != (uint)UCOBModule.IconId.Earthshaker || _targetCount >= _targets.Length)
            return;

        var id = targetEntityId != 0UL ? targetEntityId : actor.EntityId;
        _targets[_targetCount++] = id;
        _resolveSec = nowSec + 5.1f;
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)UCOBModule.Aid.EarthShaker)
            _targetCount = 0;
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId == (uint)UCOBModule.Oid.VoidzoneEarthShaker && _voidzoneCount < _voidzones.Length)
        {
            _voidzones[_voidzoneCount] = actor.PosXZ;
            _voidzoneExpireSec[_voidzoneCount] = nowSec + 18f;
            _voidzoneCount++;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_targetCount > 0 && world.NowSec > _resolveSec + 0.3f)
            _targetCount = 0;

        for (var i = _voidzoneCount - 1; i >= 0; i--)
        {
            if (world.NowSec >= _voidzoneExpireSec[i])
            {
                var rem = _voidzoneCount - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_voidzones, i + 1, _voidzones, i, rem);
                    Array.Copy(_voidzoneExpireSec, i + 1, _voidzoneExpireSec, i, rem);
                }
                _voidzoneCount--;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var origin = UCOBModule.TryFindByOid(in world, UCOBModule.Oid.BahamutPrime, out var baha)
            ? baha.PosXZ
            : Vector2.Zero;

        for (var i = 0; i < _targetCount; i++)
        {
            var tid = _targets[i];
            if (tid == world.Player.EntityId || !world.TryFindActor(tid, out var target))
                continue;

            var facing = SdkMath.FacingBetween(origin, target.PosXZ);
            sink.SubmitHazard(SdkHazardSpec.Cone(
                origin,
                facing,
                60.0f,
                MathF.PI * 0.25f,
                world.NowSec,
                _resolveSec,
                SdkHazardCertainty.AllyOwnedDynamic,
                tid,
                id: 99460u + (uint)i));
        }

        for (var i = 0; i < _voidzoneCount; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(
                _voidzones[i],
                4.0f,
                world.NowSec,
                _voidzoneExpireSec[i],
                id: 99470u + (uint)i));
        }
    }
}

/// <summary>
/// P3 灾厄三重奏（Fellruin Trio / Aetheric Profusion）跨阶段核心联动组件：
/// 从 <see cref="EncounterBlackboard.GetSpatialsByTag(string, Span{PersistedSpatialMarker})"/> 读取 P1 坦克实测放下的 3 个拘束器坐标，
/// 以巴哈姆特/奈尔相对中心方位作为参考北向调用 <see cref="EncounterBlackboard.SortClockwiseAround"/>，
/// 动态顺时针映射 <c>[0]=OT(ST), [1]=Party, [2]=MT</c>，发射 <see cref="SdkSlotAssignmentSpec"/>、<see cref="SdkGoalKind.SoakDisk"/> 与雷达高亮 <c>"MY-NL"</c>。
/// </summary>
internal sealed class UcobP3FellruinNeurolinkComponent : EncounterComponent
{
    private readonly PersistedSpatialMarker[] _sortedScratch = new PersistedSpatialMarker[3];
    private Vector2 _lockedRefNorth;
    private float _resolveDeadlineSec;
    private bool _hasLockedNorth;

    /// <summary>构造 P3 灾厄三重奏拘束器联动组件。</summary>
    public UcobP3FellruinNeurolinkComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _lockedRefNorth = Vector2.Zero;
        _resolveDeadlineSec = 0f;
        _hasLockedNorth = false;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)UCOBModule.Aid.FellruinTrio or (uint)UCOBModule.Aid.AethericProfusion)
        {
            _resolveDeadlineSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 5.0f;
            if (caster.PosXZ.LengthSquared() > 1f)
            {
                _lockedRefNorth = Vector2.Normalize(caster.PosXZ);
                _hasLockedNorth = true;
            }
        }
    }

    /// <inheritdoc />
    public override void OnActorPlayActionTimeline(in EncounterActor actor, ushort timelineId, float nowSec)
    {
        if (actor.DataId == (uint)UCOBModule.Oid.BahamutPrime && timelineId == 0x1E43 && actor.PosXZ.LengthSquared() > 1f)
        {
            _lockedRefNorth = Vector2.Normalize(actor.PosXZ);
            _hasLockedNorth = true;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var count = Blackboard.GetSpatialsByTag(UCOBModule.NeurolinkTag, _sortedScratch);
        if (count < 3)
            return;

        var refNorth = ResolveReferenceNorth(in world);
        Blackboard.SetVector2(UCOBModule.FellruinRefNorthKey, refNorth);

        var strategy = Module.ActiveStrategy;
        var isFixedSpawn = strategy.IsOption(UCOBModule.OptFellruinNeurolinkRule, "Fixed_SpawnOrder");
        var isCounterClockwise = strategy.IsOption(UCOBModule.OptFellruinNeurolinkRule, "CounterClockwise_MT_Party_OT");

        int otIdx;
        int partyIdx;
        int mtIdx;

        if (isFixedSpawn)
        {
            // 按 P1 生成先后顺序固定：0=MT, 1=Party, 2=OT。
            SortBySpawnOrder(_sortedScratch.AsSpan(0, 3));
            mtIdx = 0;
            partyIdx = 1;
            otIdx = 2;
        }
        else
        {
            EncounterBlackboard.SortClockwiseAround(Vector2.Zero, refNorth, _sortedScratch.AsSpan(0, 3));
            if (isCounterClockwise)
            {
                // 逆时针反转分配：[0]=MT, [1]=Party, [2]=OT。
                mtIdx = 0;
                partyIdx = 1;
                otIdx = 2;
            }
            else
            {
                // 顺时针默认（cn-guozi）：[0]=OT (ST), [1]=Party, [2]=MT。
                otIdx = 0;
                partyIdx = 1;
                mtIdx = 2;
            }
        }

        var resolveSec = _resolveDeadlineSec > world.NowSec ? _resolveDeadlineSec : world.NowSec + 5.0f;
        var slots = default(SdkSlotBuffer8);
        slots[0] = new SdkSlotCandidate
        {
            SlotIndex = 0,
            AnchorXZ = _sortedScratch[otIdx].PosXZ,
            CoreRadiusYalms = 1.8f,
            PreferredPosition = PartyPosition.ST,
            AllowedPositions = PartyPositionMask.All,
            IsVitalSlot = true,
            UptimeAffinity = SlotUptimeAffinity.MeleeMaxUptime
        };
        slots[1] = new SdkSlotCandidate
        {
            SlotIndex = 1,
            AnchorXZ = _sortedScratch[partyIdx].PosXZ,
            CoreRadiusYalms = 1.8f,
            PreferredPosition = PartyPosition.D4,
            AllowedPositions = PartyPositionMask.All,
            IsVitalSlot = true,
            UptimeAffinity = SlotUptimeAffinity.CasterLowMove
        };
        slots[2] = new SdkSlotCandidate
        {
            SlotIndex = 2,
            AnchorXZ = _sortedScratch[mtIdx].PosXZ,
            CoreRadiusYalms = 1.8f,
            PreferredPosition = PartyPosition.MT,
            AllowedPositions = PartyPositionMask.All,
            IsVitalSlot = true,
            UptimeAffinity = SlotUptimeAffinity.MeleeMaxUptime
        };

        sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
        {
            RuleId = (uint)UCOBModule.Aid.AethericProfusion,
            StageIndex = 0,
            Mode = SdkSlotAssignmentMode.PriorityQueue,
            SlotCount = 3,
            Slots = slots,
            ResolveAtSec = resolveSec,
            AllowedPartyMask = PartyBitMask.All8
        });

        var selfPos = world.GetPartyPosition(world.PlayerSlot);
        if (selfPos == PartyPosition.None)
            selfPos = world.Player.PartyPosition;

        var assignedIdx = selfPos switch
        {
            PartyPosition.ST => otIdx,
            PartyPosition.MT => mtIdx,
            _ => partyIdx
        };
        var myNeurolinkPos = _sortedScratch[assignedIdx].PosXZ;
        Blackboard.SetVector2(UCOBModule.AssignedNeurolinkKey, myNeurolinkPos);

        sink.SubmitGoal(new SdkGoalSpec
        {
            Kind = SdkGoalKind.SoakDisk,
            TargetXZ = myNeurolinkPos,
            RadiusYalms = 1.6f,
            Weight = 16.0f,
            StartSec = world.NowSec,
            EndSec = resolveSec,
            DeadbandYalms = 0.25f,
            IsMandatory = true
        });

        sink.SubmitRadarMarker(new SdkRadarMarkerSpec
        {
            Id = 99051u,
            Kind = SdkRadarMarkerKind.CircleRing,
            PosXZ = myNeurolinkPos,
            RadiusYalms = 2.0f,
            ColorRgba = 0xFF33FF88u,
            Label = "MY-NL"
        });
    }

    private static void SortBySpawnOrder(Span<PersistedSpatialMarker> span)
    {
        for (var i = 1; i < span.Length; i++)
        {
            var key = span[i];
            var j = i - 1;
            while (j >= 0 && span[j].SpawnOrder > key.SpawnOrder)
            {
                span[j + 1] = span[j];
                j--;
            }
            span[j + 1] = key;
        }
    }

    private Vector2 ResolveReferenceNorth(in EncounterWorldView world)
    {
        if (UCOBModule.TryFindByOid(in world, UCOBModule.Oid.BahamutPrime, out var baha) && baha.PosXZ.LengthSquared() > 1f)
        {
            _lockedRefNorth = Vector2.Normalize(baha.PosXZ);
            _hasLockedNorth = true;
            return _lockedRefNorth;
        }

        if (_hasLockedNorth)
            return _lockedRefNorth;

        if (UCOBModule.TryFindByOid(in world, UCOBModule.Oid.NaelDeusDarnus, out var nael) && nael.PosXZ.LengthSquared() > 1f)
            return Vector2.Normalize(nael.PosXZ);

        return SdkMath.TrueNorthXZ;
    }
}

/// <summary>
/// P3 百万核爆/天地三重奏踩塔优先级组件：
/// 按攻略选项 <c>heavensfall.tower_priority</c>（<c>H1MTSTD1D2D3D4H2</c> / <c>MTSTH1H2D1D2D3D4</c>）与 <see cref="EncounterWorldView.GetPartyPosition"/>
/// 为 8 座以内踩塔分配 <see cref="PartyPosition"/> 与 <see cref="SlotUptimeAffinity"/>，零堆分配。
/// </summary>
internal sealed class UcobP3TowerPriorityComponent : EncounterComponent
{
    private static readonly PartyPosition[] OrderHealerBookends =
    [
        PartyPosition.H1, PartyPosition.MT, PartyPosition.ST, PartyPosition.D1,
        PartyPosition.D2, PartyPosition.D3, PartyPosition.D4, PartyPosition.H2
    ];

    private static readonly PartyPosition[] OrderStandardRoles =
    [
        PartyPosition.MT, PartyPosition.ST, PartyPosition.H1, PartyPosition.H2,
        PartyPosition.D1, PartyPosition.D2, PartyPosition.D3, PartyPosition.D4
    ];

    private readonly Vector2[] _towers = new Vector2[8];
    private readonly float[] _endSec = new float[8];
    private int _count;

    /// <summary>构造 P3 策略化踩塔优先级组件。</summary>
    public UcobP3TowerPriorityComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset() => _count = 0;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != (uint)UCOBModule.Aid.MegaflareTower || _count >= _towers.Length)
            return;

        _towers[_count] = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
        _endSec[_count] = cast.EndSec > nowSec ? cast.EndSec : nowSec + 6.0f;
        _count++;
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)UCOBModule.Aid.MegaflareTower)
            _count = 0;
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
                    Array.Copy(_towers, i + 1, _towers, i, rem);
                    Array.Copy(_endSec, i + 1, _endSec, i, rem);
                }
                _count--;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_count == 0)
            return;

        var useStandard = Module.ActiveStrategy.IsOption(UCOBModule.OptHeavensfallTowerPriority, "MTSTH1H2D1D2D3D4");
        var order = useStandard ? OrderStandardRoles : OrderHealerBookends;
        var cwSign = Module.ActiveStrategy.PreferClockwise ? 1f : -1f;

        Span<int> sortedIndices = stackalloc int[8];
        Span<float> angles = stackalloc float[8];
        for (var i = 0; i < _count; i++)
        {
            sortedIndices[i] = i;
            var ang = MathF.Atan2(_towers[i].X, -_towers[i].Y) * cwSign;
            if (ang < 0f)
                ang += MathF.PI * 2f;
            angles[i] = ang;
        }

        for (var i = 1; i < _count; i++)
        {
            var kIdx = sortedIndices[i];
            var kAng = angles[i];
            var j = i - 1;
            while (j >= 0 && angles[j] > kAng)
            {
                sortedIndices[j + 1] = sortedIndices[j];
                angles[j + 1] = angles[j];
                j--;
            }
            sortedIndices[j + 1] = kIdx;
            angles[j + 1] = kAng;
        }

        var selfPos = world.GetPartyPosition(world.PlayerSlot);
        if (selfPos == PartyPosition.None)
            selfPos = world.Player.PartyPosition;

        var slots = default(SdkSlotBuffer8);
        var earliestSec = float.MaxValue;
        var myAssignedTower = -1;
        for (var i = 0; i < _count; i++)
        {
            var srcIdx = sortedIndices[i];
            var pos = _towers[srcIdx];
            var preferred = order[i % order.Length];
            var distFromCenter = pos.Length();
            var affinity = preferred is PartyPosition.MT or PartyPosition.ST or PartyPosition.D1 or PartyPosition.D2
                ? SlotUptimeAffinity.MeleeMaxUptime
                : (preferred == PartyPosition.D3 || distFromCenter >= 14f
                    ? SlotUptimeAffinity.OuterBait
                    : SlotUptimeAffinity.CasterLowMove);

            slots[i] = new SdkSlotCandidate
            {
                SlotIndex = (byte)i,
                AnchorXZ = pos,
                CoreRadiusYalms = 3.0f,
                PreferredPosition = preferred,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true,
                UptimeAffinity = affinity
            };

            if (_endSec[srcIdx] < earliestSec)
                earliestSec = _endSec[srcIdx];
            if (selfPos == preferred)
                myAssignedTower = srcIdx;
        }

        sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
        {
            RuleId = (uint)UCOBModule.Aid.MegaflareTower,
            StageIndex = 0,
            Mode = SdkSlotAssignmentMode.PriorityQueue,
            SlotCount = (byte)_count,
            Slots = slots,
            ResolveAtSec = earliestSec,
            AllowedPartyMask = PartyBitMask.All8
        });

        if (myAssignedTower >= 0)
        {
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.SoakDisk,
                TargetXZ = _towers[myAssignedTower],
                RadiusYalms = 2.6f,
                Weight = 11.0f,
                StartSec = world.NowSec,
                EndSec = _endSec[myAssignedTower],
                IsMandatory = true
            });
        }
    }
}

/// <summary>
/// P3 群龙八重奏（Grand Octet）组件：
/// 识别巴哈正点逆时针/斜点顺时针绕场方向，强制申报 <see cref="SdkSprintPriority.MandatoryHard"/> 疾跑窗，
/// 并追踪全部 8 龙俯冲直线危险区与顺逆安全点。
/// </summary>
internal sealed class UcobP3GrandOctetComponent : EncounterComponent
{
    private readonly Vector2[] _activeOrigins = new Vector2[8];
    private readonly float[] _activeFacings = new float[8];
    private readonly float[] _activeLengths = new float[8];
    private readonly float[] _activeHalfWidths = new float[8];
    private readonly float[] _activeEndSec = new float[8];
    private readonly ulong[] _activeIds = new ulong[8];
    private int _activeCount;

    private float _octetStartSec;
    private int _diveOrder; // +1 CCW, -1 CW
    private Vector2 _initialSafeSpotXZ;

    /// <summary>构造群龙八重奏组件。</summary>
    public UcobP3GrandOctetComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _activeCount = 0;
        _octetStartSec = 0f;
        _diveOrder = 0;
        _initialSafeSpotXZ = Vector2.Zero;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)UCOBModule.Aid.GrandOctet)
        {
            _octetStartSec = nowSec;
            return;
        }

        var (len, hw) = cast.ActionId switch
        {
            (uint)UCOBModule.Aid.Cauterize1 or (uint)UCOBModule.Aid.Cauterize2 or (uint)UCOBModule.Aid.Cauterize3
                or (uint)UCOBModule.Aid.Cauterize4 or (uint)UCOBModule.Aid.Cauterize5 => (52.0f, 10.0f),
            (uint)UCOBModule.Aid.LunarDive or (uint)UCOBModule.Aid.TwistingDive => (63.96f, 4.0f),
            (uint)UCOBModule.Aid.MegaflareDive => (64.2f, 6.0f),
            _ => (0f, 0f)
        };

        if (len > 0f && _activeCount < _activeOrigins.Length)
        {
            _activeIds[_activeCount] = caster.EntityId;
            _activeOrigins[_activeCount] = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
            _activeFacings[_activeCount] = cast.RotationRad;
            _activeLengths[_activeCount] = len;
            _activeHalfWidths[_activeCount] = hw;
            _activeEndSec[_activeCount] = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4.0f;
            _activeCount++;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        for (var i = _activeCount - 1; i >= 0; i--)
        {
            if (_activeIds[i] == caster.EntityId)
            {
                var rem = _activeCount - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_activeIds, i + 1, _activeIds, i, rem);
                    Array.Copy(_activeOrigins, i + 1, _activeOrigins, i, rem);
                    Array.Copy(_activeFacings, i + 1, _activeFacings, i, rem);
                    Array.Copy(_activeLengths, i + 1, _activeLengths, i, rem);
                    Array.Copy(_activeHalfWidths, i + 1, _activeHalfWidths, i, rem);
                    Array.Copy(_activeEndSec, i + 1, _activeEndSec, i, rem);
                }
                _activeCount--;
                break;
            }
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_octetStartSec <= 0f)
            _octetStartSec = world.NowSec;

        if (_diveOrder == 0 && UCOBModule.TryFindByOid(in world, UCOBModule.Oid.BahamutPrime, out var baha) && baha.PosXZ.LengthSquared() > 1f)
        {
            var angleRad = SdkMath.FacingFromDirection(baha.PosXZ);
            var sector = (int)MathF.Round(angleRad / (MathF.PI * 0.25f));
            var intercardinal = (sector & 1) != 0;
            _diveOrder = intercardinal ? -1 : 1;
            var oppositeDir = -Vector2.Normalize(baha.PosXZ);
            _initialSafeSpotXZ = oppositeDir * 19.0f;
            Blackboard.SetInt64("ucob_octet_dive_order", _diveOrder);
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        // 群龙绕场强硬疾跑窗口声明（MandatoryHard）。
        if (world.NowSec <= _octetStartSec + 18.0f)
        {
            sink.SubmitSprintWindow(new SdkSprintWindowSpec
            {
                WindowId = 99590u,
                Priority = SdkSprintPriority.MandatoryHard,
                StartSec = _octetStartSec,
                EndSec = _octetStartSec + 14.0f,
                MinDistanceYalms = 24.0f,
                ReasonCode = "ucob_grand_octet"
            });
        }

        for (var i = 0; i < _activeCount; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Rect(
                _activeOrigins[i],
                _activeFacings[i],
                _activeLengths[i],
                _activeHalfWidths[i],
                world.NowSec,
                _activeEndSec[i],
                ownerEntityId: _activeIds[i],
                id: 99591u + (uint)i,
                dangerWeight: 4.5f));
        }

        if (_activeCount == 0 && _initialSafeSpotXZ.LengthSquared() > 1f)
        {
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.PointAnchor,
                TargetXZ = _initialSafeSpotXZ,
                RadiusYalms = 1.5f,
                Weight = 8.0f,
                StartSec = world.NowSec,
                EndSec = _octetStartSec + 12.0f,
                IsMandatory = false
            });
        }
    }
}

/// <summary>
/// P5 黄金巴哈百万核爆（Teraflare）转场集合组件：
/// 优先引导全队至 P1 拘束器几何质心（或黑板首个拘束器）迎接转场，零堆分配。
/// </summary>
internal sealed class UcobP5TeraflareStackComponent : EncounterComponent
{
    private bool _active;
    private float _endSec;

    /// <summary>构造 P5 百万核爆集合组件。</summary>
    public UcobP5TeraflareStackComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _active = false;
        _endSec = 0f;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)UCOBModule.Aid.Teraflare or (uint)UCOBModule.Aid.FlamesOfRebirth)
        {
            _active = true;
            _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 6.0f;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)UCOBModule.Aid.Teraflare)
        {
            _active = true;
            _endSec = nowSec + 4.5f;
        }
        else if (cast.ActionId == (uint)UCOBModule.Aid.FlamesOfRebirth)
        {
            _active = false;
        }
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

        var links = default(SpatialMarkerBuffer8);
        var count = Blackboard.GetSpatialsByTag(UCOBModule.NeurolinkTag, links);
        var gatherXZ = Vector2.Zero;
        if (count > 0)
        {
            for (var i = 0; i < count; i++)
                gatherXZ += links[i].PosXZ;
            gatherXZ /= count;
        }

        sink.SubmitGoal(new SdkGoalSpec
        {
            Kind = SdkGoalKind.SoakDisk,
            TargetXZ = gatherXZ,
            RadiusYalms = 2.0f,
            Weight = 12.0f,
            StartSec = world.NowSec,
            EndSec = _endSec,
            DeadbandYalms = 0.3f,
            IsMandatory = true
        });
    }
}
