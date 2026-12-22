using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust.EncounterSdk.Components;

/// <summary>
/// 引导远离人群（BaitAway）组件：追踪被点名引导 AOE 的成员，提交动态危险原语与非引导者的避让目标。
/// </summary>
public sealed class BaitAway : EncounterComponent
{
    /// <summary>最大并发引导数。</summary>
    public const int MaxBaits = 8;

    private struct BaitEntry
    {
        public ulong SourceEntityId;
        public ulong TargetEntityId;
        public float ActivationSec;
    }

    private readonly BaitEntry[] _baits = new BaitEntry[MaxBaits];
    private int _count;

    /// <summary>构造引导远离组件。</summary>
    public BaitAway(
        EncounterModule module,
        SdkHazardShape shape,
        float param1,
        float param2 = 0f,
        bool centerAtTarget = true,
        uint iconId = 0u,
        uint actionId = 0u,
        float defaultDelaySec = 5f)
        : base(module)
    {
        Shape = shape;
        Param1 = MathF.Max(0.5f, param1);
        Param2 = MathF.Max(0f, param2);
        CenterAtTarget = centerAtTarget;
        IconId = iconId;
        ActionId = actionId;
        DefaultDelaySec = MathF.Max(0.5f, defaultDelaySec);
    }

    /// <summary>引导攻击形状。</summary>
    public SdkHazardShape Shape { get; }

    /// <summary>主尺寸参数。</summary>
    public float Param1 { get; }

    /// <summary>次尺寸参数。</summary>
    public float Param2 { get; }

    /// <summary>是否以目标为中心（false 表示从来源指向目标的扇形/直线）。</summary>
    public bool CenterAtTarget { get; }

    /// <summary>触发引导的头标 ID。</summary>
    public uint IconId { get; }

    /// <summary>触发或结算的动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>头标出现后的默认延时秒数。</summary>
    public float DefaultDelaySec { get; }

    /// <summary>当前活跃引导数量。</summary>
    public int ActiveBaitCount => _count;

    /// <summary>显式添加一条引导记录。</summary>
    public bool AddBait(ulong sourceEntityId, ulong targetEntityId, float activationSec)
    {
        if (_count >= MaxBaits || targetEntityId == 0UL)
            return false;
        _baits[_count++] = new BaitEntry
        {
            SourceEntityId = sourceEntityId,
            TargetEntityId = targetEntityId,
            ActivationSec = activationSec
        };
        return true;
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_baits, 0, _count);
        _count = 0;
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (IconId != 0u && iconId == IconId)
        {
            var targetId = targetEntityId != 0UL ? targetEntityId : actor.EntityId;
            AddBait(actor.EntityId, targetId, nowSec + DefaultDelaySec);
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (ActionId == 0u || cast.ActionId != ActionId)
            return;

        for (var i = _count - 1; i >= 0; i--)
        {
            if (_baits[i].TargetEntityId == cast.TargetEntityId || cast.TargetEntityId == 0UL)
                RemoveAt(i);
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec > _baits[i].ActivationSec + 0.15f)
                RemoveAt(i);
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            ref readonly var bait = ref _baits[i];
            if (!world.TryFindActor(bait.TargetEntityId, out var target))
                continue;

            var isSelf = bait.TargetEntityId == world.Player.EntityId;
            var certainty = isSelf ? SdkHazardCertainty.SelfOwnedDynamic : SdkHazardCertainty.AllyOwnedDynamic;

            if (CenterAtTarget)
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    target.PosXZ,
                    Param1,
                    world.NowSec,
                    bait.ActivationSec,
                    certainty,
                    bait.TargetEntityId,
                    (uint)(6000 + i)));
            }
            else
            {
                var sourcePos = world.TryFindActor(bait.SourceEntityId, out var src)
                    ? src.PosXZ
                    : (world.HasPrimaryBoss ? world.PrimaryBoss.PosXZ : Vector2.Zero);
                var facing = SdkMath.FacingBetween(sourcePos, target.PosXZ);
                var hazard = Shape == SdkHazardShape.Rect
                    ? SdkHazardSpec.Rect(sourcePos, facing, Param1, Param2 > 0f ? Param2 : 2f, world.NowSec, bait.ActivationSec,
                        certainty: certainty, ownerEntityId: bait.TargetEntityId, id: (uint)(6000 + i))
                    : SdkHazardSpec.Cone(sourcePos, facing, Param1, Param2 > 0f ? Param2 : MathF.PI / 6f, world.NowSec, bait.ActivationSec,
                        certainty: certainty, ownerEntityId: bait.TargetEntityId, id: (uint)(6000 + i));
                sink.SubmitHazard(hazard);
            }

            if (!isSelf)
            {
                sink.SubmitGoal(new SdkGoalSpec
                {
                    Kind = SdkGoalKind.StayOutside,
                    TargetXZ = target.PosXZ,
                    RadiusYalms = Param1 + 1f,
                    TargetEntityId = bait.TargetEntityId,
                    Weight = 3f,
                    StartSec = world.NowSec,
                    EndSec = bait.ActivationSec
                });
            }
        }
    }

    private void RemoveAt(int index)
    {
        var remaining = _count - index - 1;
        if (remaining > 0)
            Array.Copy(_baits, index + 1, _baits, index, remaining);
        _baits[--_count] = default;
    }
}

/// <summary>
/// Boss 顺劈（Cleave）组件：对主仇恨目标方向持续或咏唱期输出扇形/矩形危险区，并向主坦输出减伤提示。
/// </summary>
public sealed class Cleave : EncounterComponent
{
    private bool _activeCast;
    private float _castEndSec;
    private ulong _casterId;

    /// <summary>构造 Boss 顺劈组件。</summary>
    public Cleave(
        EncounterModule module,
        uint actionId,
        SdkHazardShape shape,
        float param1,
        float param2,
        bool activeOnlyDuringCast = true)
        : base(module)
    {
        ActionId = actionId;
        Shape = shape;
        Param1 = MathF.Max(1f, param1);
        Param2 = MathF.Max(0.1f, param2);
        ActiveOnlyDuringCast = activeOnlyDuringCast;
    }

    /// <summary>顺劈动作 ID（0 表示常驻平 A 顺劈）。</summary>
    public uint ActionId { get; }

    /// <summary>顺劈形状（Cone / Rect / Circle）。</summary>
    public SdkHazardShape Shape { get; }

    /// <summary>主尺寸。</summary>
    public float Param1 { get; }

    /// <summary>次尺寸。</summary>
    public float Param2 { get; }

    /// <summary>是否仅在咏唱期间激活。</summary>
    public bool ActiveOnlyDuringCast { get; }

    /// <inheritdoc />
    public override void Reset()
    {
        _activeCast = false;
        _casterId = 0UL;
        _castEndSec = 0f;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (ActionId != 0u && cast.ActionId == ActionId)
        {
            _activeCast = true;
            _casterId = caster.EntityId;
            _castEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (ActionId != 0u && cast.ActionId == ActionId)
            _activeCast = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (ActiveOnlyDuringCast && !_activeCast)
            return;

        EncounterActor boss;
        if (_casterId != 0UL && world.TryFindActor(_casterId, out var found))
            boss = found;
        else if (world.HasPrimaryBoss)
            boss = world.PrimaryBoss;
        else
            return;

        var targetId = boss.TargetId;
        var facing = boss.FacingRad;
        if (targetId != 0UL && world.TryFindActor(targetId, out var target))
            facing = SdkMath.FacingBetween(boss.PosXZ, target.PosXZ);

        var endSec = _activeCast ? _castEndSec : world.NowSec + 1.5f;
        var isTargetSelf = targetId == world.Player.EntityId;

        if (!isTargetSelf)
        {
            var hazard = Shape switch
            {
                SdkHazardShape.Rect => SdkHazardSpec.Rect(boss.PosXZ, facing, Param1, Param2, world.NowSec, endSec,
                    ownerEntityId: boss.EntityId, id: ActionId != 0u ? ActionId : 6100u),
                SdkHazardShape.Circle => SdkHazardSpec.Circle(
                    targetId != 0UL && world.TryFindActor(targetId, out var t) ? t.PosXZ : boss.PosXZ,
                    Param1, world.NowSec, endSec, ownerEntityId: boss.EntityId, id: ActionId != 0u ? ActionId : 6100u),
                _ => SdkHazardSpec.Cone(boss.PosXZ, facing, Param1, Param2, world.NowSec, endSec,
                    ownerEntityId: boss.EntityId, id: ActionId != 0u ? ActionId : 6100u)
            };
            sink.SubmitHazard(hazard);
        }
        else
        {
            sink.SubmitCombatHint(new SdkCombatHintSpec
            {
                Kind = SdkCombatHintKind.Mitigation,
                SourceEntityId = boss.EntityId,
                TargetEntityId = targetId,
                ActionOrStatusId = ActionId,
                TriggerAtSec = endSec,
                Severity = 4,
                HintCode = "cleave_tankbuster"
            });
        }
    }
}

/// <summary>
/// 八方扇形引导（Protean）组件：以施法者为中心向每位小队成员方向投影扇形危险，并可选提交八方时钟槽位分配。
/// </summary>
public sealed class Protean : EncounterComponent
{
    private bool _active;
    private Vector2 _originXZ;
    private float _startSec;
    private float _endSec;

    /// <summary>构造八方引导组件。</summary>
    public Protean(
        EncounterModule module,
        uint actionId,
        float radiusYalms,
        float halfAngleRad,
        float clockSpotRadiusYalms = 6f)
        : base(module)
    {
        ActionId = actionId;
        RadiusYalms = MathF.Max(1f, radiusYalms);
        HalfAngleRad = Math.Clamp(halfAngleRad, 0.05f, MathF.PI / 2f);
        ClockSpotRadiusYalms = MathF.Max(1f, clockSpotRadiusYalms);
    }

    /// <summary>触发动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>扇形半径。</summary>
    public float RadiusYalms { get; }

    /// <summary>扇形半角（弧度）。</summary>
    public float HalfAngleRad { get; }

    /// <summary>时钟点推荐站位半径。</summary>
    public float ClockSpotRadiusYalms { get; }

    /// <summary>激活一次八方引导窗口。</summary>
    public void Activate(Vector2 originXZ, float startSec, float endSec)
    {
        _active = true;
        _originXZ = originXZ;
        _startSec = startSec;
        _endSec = endSec;
    }

    /// <inheritdoc />
    public override void Reset() => _active = false;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (ActionId != 0u && cast.ActionId == ActionId)
            Activate(caster.PosXZ, nowSec, cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f);
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (ActionId != 0u && cast.ActionId == ActionId)
            _active = false;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_active && world.NowSec > _endSec + 0.1f)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        for (var i = 0; i < world.Party.Length; i++)
        {
            var member = world.Party[i];
            if (member.IsDead || member.EntityId == world.Player.EntityId)
                continue;

            var facing = SdkMath.FacingBetween(_originXZ, member.PosXZ);
            sink.SubmitHazard(SdkHazardSpec.Cone(
                _originXZ,
                facing,
                RadiusYalms,
                HalfAngleRad,
                _startSec,
                _endSec,
                SdkHazardCertainty.AllyOwnedDynamic,
                member.EntityId,
                (uint)(6200 + i)));
        }

        var slotCount = Math.Min(world.Party.Length, 8);
        if (slotCount > 0)
        {
            var slots = default(SdkSlotBuffer8);
            for (var i = 0; i < slotCount; i++)
            {
                var angle = (SdkMath.TwoPi / slotCount) * i;
                var dir = SdkMath.DirectionFromFacing(angle);
                slots[i] = new SdkSlotCandidate
                {
                    SlotIndex = (byte)i,
                    AnchorXZ = _originXZ + (dir * ClockSpotRadiusYalms),
                    CoreRadiusYalms = 1.5f,
                    PreferredPosition = (PartyPosition)(i + 1),
                    AllowedPositions = PartyPositionMask.All
                };
            }

            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = ActionId != 0u ? ActionId : 6200u,
                Mode = SdkSlotAssignmentMode.PriorityQueue,
                SlotCount = (byte)slotCount,
                Slots = slots,
                ResolveAtSec = _endSec,
                AllowedPartyMask = PartyBitMask.All8
            });
        }
    }
}

/// <summary>
/// 分摊实例描述（值类型）。
/// </summary>
public readonly struct StackInstance
{
    /// <summary>分摊中心目标 ObjectId。</summary>
    public ulong TargetEntityId { get; init; }

    /// <summary>分摊半径（雅尔姆）。</summary>
    public float RadiusYalms { get; init; }

    /// <summary>最小分摊人数。</summary>
    public int MinStackSize { get; init; }

    /// <summary>最大分摊人数。</summary>
    public int MaxStackSize { get; init; }

    /// <summary>禁止参与该分摊的成员位掩码。</summary>
    public PartyBitMask ForbiddenMask { get; init; }

    /// <summary>判定结算时刻（秒）。</summary>
    public float ActivationSec { get; init; }
}

/// <summary>
/// 分散实例描述（值类型）。
/// </summary>
public readonly struct SpreadInstance
{
    /// <summary>分散目标 ObjectId。</summary>
    public ulong TargetEntityId { get; init; }

    /// <summary>分散半径（雅尔姆）。</summary>
    public float RadiusYalms { get; init; }

    /// <summary>判定结算时刻（秒）。</summary>
    public float ActivationSec { get; init; }
}

/// <summary>
/// 通用分摊/分散组合核心组件（预分配 8 分摊 + 8 分散槽位，零堆分配）。
/// </summary>
public class StackSpreadGeneric : EncounterComponent
{
    /// <summary>最大并发分摊或分散条目数。</summary>
    public const int MaxEntries = 8;

    private readonly StackInstance[] _stacks = new StackInstance[MaxEntries];
    private readonly SpreadInstance[] _spreads = new SpreadInstance[MaxEntries];
    private int _stackCount;
    private int _spreadCount;

    /// <summary>构造通用分摊/分散组件。</summary>
    public StackSpreadGeneric(EncounterModule module, bool alwaysShowSpreads = true)
        : base(module)
    {
        AlwaysShowSpreads = alwaysShowSpreads;
    }

    /// <summary>是否始终向非点名者提交队友分散圆禁区。</summary>
    public bool AlwaysShowSpreads { get; }

    /// <summary>当前活跃分摊数量。</summary>
    public int StackCount => _stackCount;

    /// <summary>当前活跃分散数量。</summary>
    public int SpreadCount => _spreadCount;

    /// <summary>添加一个分摊条目。</summary>
    public bool AddStack(in StackInstance stack)
    {
        if (_stackCount >= MaxEntries || stack.TargetEntityId == 0UL)
            return false;
        _stacks[_stackCount++] = stack;
        return true;
    }

    /// <summary>添加一个分散条目。</summary>
    public bool AddSpread(in SpreadInstance spread)
    {
        if (_spreadCount >= MaxEntries || spread.TargetEntityId == 0UL)
            return false;
        _spreads[_spreadCount++] = spread;
        return true;
    }

    /// <summary>按目标实体移除分摊条目。</summary>
    public void RemoveStackByTarget(ulong targetEntityId)
    {
        for (var i = _stackCount - 1; i >= 0; i--)
        {
            if (_stacks[i].TargetEntityId == targetEntityId)
                RemoveStackAt(i);
        }
    }

    /// <summary>按目标实体移除分散条目。</summary>
    public void RemoveSpreadByTarget(ulong targetEntityId)
    {
        for (var i = _spreadCount - 1; i >= 0; i--)
        {
            if (_spreads[i].TargetEntityId == targetEntityId)
                RemoveSpreadAt(i);
        }
    }

    /// <summary>清空全部活跃分摊与分散条目。</summary>
    public void ClearAll()
    {
        Array.Clear(_stacks, 0, _stackCount);
        Array.Clear(_spreads, 0, _spreadCount);
        _stackCount = 0;
        _spreadCount = 0;
    }

    /// <inheritdoc />
    public override void Reset() => ClearAll();

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _stackCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _stacks[i].ActivationSec + 0.15f)
                RemoveStackAt(i);
        }

        for (var i = _spreadCount - 1; i >= 0; i--)
        {
            if (world.NowSec > _spreads[i].ActivationSec + 0.15f)
                RemoveSpreadAt(i);
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var selfSpread = false;
        var spreadMask = PartyBitMask.Empty;
        var earliestSpreadSec = float.MaxValue;
        var spreadRadius = 0f;

        for (var i = 0; i < _spreadCount; i++)
        {
            ref readonly var sp = ref _spreads[i];
            if (sp.TargetEntityId == world.Player.EntityId)
                selfSpread = true;

            if (world.TryFindPartySlot(sp.TargetEntityId, out var slot))
                spreadMask = spreadMask.With(slot);

            if (sp.ActivationSec < earliestSpreadSec)
            {
                earliestSpreadSec = sp.ActivationSec;
                spreadRadius = sp.RadiusYalms;
            }

            if (world.TryFindActor(sp.TargetEntityId, out var actor) &&
                (AlwaysShowSpreads || sp.TargetEntityId != world.Player.EntityId))
            {
                var isSelf = sp.TargetEntityId == world.Player.EntityId;
                if (!isSelf)
                {
                    sink.SubmitHazard(SdkHazardSpec.Circle(
                        actor.PosXZ,
                        sp.RadiusYalms,
                        world.NowSec,
                        sp.ActivationSec,
                        SdkHazardCertainty.AllyOwnedDynamic,
                        sp.TargetEntityId,
                        (uint)(6400 + i)));
                }
            }
        }

        if (_spreadCount > 0)
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = 6400u,
                AffectedPartyMask = spreadMask,
                RadiusYalms = spreadRadius,
                ResolveAtSec = earliestSpreadSec,
                RequiresSpread = true
            });
        }

        var selfSlot = world.PlayerSlot;
        for (var i = 0; i < _stackCount; i++)
        {
            ref readonly var st = ref _stacks[i];
            if (!world.TryFindActor(st.TargetEntityId, out var target))
                continue;

            var forbidden = selfSpread || (selfSlot >= 0 && st.ForbiddenMask.Has(selfSlot));
            if (forbidden && st.TargetEntityId != world.Player.EntityId)
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    target.PosXZ,
                    st.RadiusYalms,
                    world.NowSec,
                    st.ActivationSec,
                    SdkHazardCertainty.AllyOwnedDynamic,
                    st.TargetEntityId,
                    (uint)(6500 + i)));
            }
            else
            {
                sink.SubmitGoal(new SdkGoalSpec
                {
                    Kind = SdkGoalKind.StackOnAlly,
                    TargetXZ = target.PosXZ,
                    RadiusYalms = st.RadiusYalms,
                    TargetEntityId = st.TargetEntityId,
                    Weight = 5f,
                    StartSec = world.NowSec,
                    EndSec = st.ActivationSec,
                    IsMandatory = true
                });
            }
        }
    }

    /// <summary>获取第 <paramref name="index"/> 条分摊记录。</summary>
    protected ref readonly StackInstance GetStack(int index) => ref _stacks[index];

    private void RemoveStackAt(int index)
    {
        var remaining = _stackCount - index - 1;
        if (remaining > 0)
            Array.Copy(_stacks, index + 1, _stacks, index, remaining);
        _stacks[--_stackCount] = default;
    }

    private void RemoveSpreadAt(int index)
    {
        var remaining = _spreadCount - index - 1;
        if (remaining > 0)
            Array.Copy(_spreads, index + 1, _spreads, index, remaining);
        _spreads[--_spreadCount] = default;
    }
}

/// <summary>按技能咏唱目标自动注册分摊的组件。</summary>
public sealed class StackWithCastTargets : StackSpreadGeneric
{
    /// <summary>构造咏唱目标分摊组件。</summary>
    public StackWithCastTargets(
        EncounterModule module,
        uint actionId,
        float radiusYalms,
        int minStackSize = 2,
        int maxStackSize = 8)
        : base(module)
    {
        ActionId = actionId;
        RadiusYalms = MathF.Max(1f, radiusYalms);
        MinStackSize = minStackSize;
        MaxStackSize = maxStackSize;
    }

    /// <summary>监听的分摊动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>分摊半径。</summary>
    public float RadiusYalms { get; }

    /// <summary>最小人数。</summary>
    public int MinStackSize { get; }

    /// <summary>最大人数。</summary>
    public int MaxStackSize { get; }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != ActionId || cast.TargetEntityId == 0UL)
            return;
        AddStack(new StackInstance
        {
            TargetEntityId = cast.TargetEntityId,
            RadiusYalms = RadiusYalms,
            MinStackSize = MinStackSize,
            MaxStackSize = MaxStackSize,
            ActivationSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f
        });
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == ActionId)
            RemoveStackByTarget(cast.TargetEntityId);
    }
}

/// <summary>按技能咏唱目标自动注册分散的组件。</summary>
public sealed class SpreadFromCastTargets : StackSpreadGeneric
{
    /// <summary>构造咏唱目标分散组件。</summary>
    public SpreadFromCastTargets(EncounterModule module, uint actionId, float radiusYalms)
        : base(module)
    {
        ActionId = actionId;
        RadiusYalms = MathF.Max(1f, radiusYalms);
    }

    /// <summary>监听的分散动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>分散半径。</summary>
    public float RadiusYalms { get; }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != ActionId || cast.TargetEntityId == 0UL)
            return;
        AddSpread(new SpreadInstance
        {
            TargetEntityId = cast.TargetEntityId,
            RadiusYalms = RadiusYalms,
            ActivationSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f
        });
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == ActionId)
            RemoveSpreadByTarget(cast.TargetEntityId);
    }
}

/// <summary>按头顶标点（Headmarker）自动注册分摊的组件。</summary>
public sealed class StackWithIcon : StackSpreadGeneric
{
    /// <summary>构造头标分摊组件。</summary>
    public StackWithIcon(
        EncounterModule module,
        uint iconId,
        uint actionId,
        float radiusYalms,
        float activationDelaySec = 5f,
        int minStackSize = 2,
        int maxStackSize = 8)
        : base(module)
    {
        IconId = iconId;
        ActionId = actionId;
        RadiusYalms = MathF.Max(1f, radiusYalms);
        ActivationDelaySec = MathF.Max(0.5f, activationDelaySec);
        MinStackSize = minStackSize;
        MaxStackSize = maxStackSize;
    }

    /// <summary>头标 ID。</summary>
    public uint IconId { get; }

    /// <summary>结算动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>分摊半径。</summary>
    public float RadiusYalms { get; }

    /// <summary>延时秒数。</summary>
    public float ActivationDelaySec { get; }

    /// <summary>最小分摊人数。</summary>
    public int MinStackSize { get; }

    /// <summary>最大分摊人数。</summary>
    public int MaxStackSize { get; }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (iconId != IconId)
            return;
        var target = targetEntityId != 0UL ? targetEntityId : actor.EntityId;
        AddStack(new StackInstance
        {
            TargetEntityId = target,
            RadiusYalms = RadiusYalms,
            MinStackSize = MinStackSize,
            MaxStackSize = MaxStackSize,
            ActivationSec = nowSec + ActivationDelaySec
        });
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (ActionId != 0u && cast.ActionId == ActionId)
            RemoveStackByTarget(cast.TargetEntityId);
    }
}

/// <summary>按头顶标点（Headmarker）自动注册分散的组件。</summary>
public sealed class SpreadFromIcon : StackSpreadGeneric
{
    /// <summary>构造头标分散组件。</summary>
    public SpreadFromIcon(
        EncounterModule module,
        uint iconId,
        uint actionId,
        float radiusYalms,
        float activationDelaySec = 5f)
        : base(module)
    {
        IconId = iconId;
        ActionId = actionId;
        RadiusYalms = MathF.Max(1f, radiusYalms);
        ActivationDelaySec = MathF.Max(0.5f, activationDelaySec);
    }

    /// <summary>头标 ID。</summary>
    public uint IconId { get; }

    /// <summary>结算动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>分散半径。</summary>
    public float RadiusYalms { get; }

    /// <summary>延时秒数。</summary>
    public float ActivationDelaySec { get; }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (iconId != IconId)
            return;
        var target = targetEntityId != 0UL ? targetEntityId : actor.EntityId;
        AddSpread(new SpreadInstance
        {
            TargetEntityId = target,
            RadiusYalms = RadiusYalms,
            ActivationSec = nowSec + ActivationDelaySec
        });
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (ActionId != 0u && cast.ActionId == ActionId)
            RemoveSpreadByTarget(cast.TargetEntityId);
    }
}

/// <summary>
/// 严格职能配平分摊+分散组合组件（同时提交 <see cref="SdkSlotAssignmentMode.RoleBalancedPairStack"/> 槽位规约）。
/// </summary>
public sealed class StrictStackSpread : StackSpreadGeneric
{
    /// <summary>构造严格配平分摊/分散组件。</summary>
    public StrictStackSpread(EncounterModule module, uint ruleId = 6600u)
        : base(module)
    {
        RuleId = ruleId;
    }

    /// <summary>规则稳定 ID。</summary>
    public uint RuleId { get; }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        base.Emit(in world, sink);

        if (StackCount <= 0)
            return;

        var slots = default(SdkSlotBuffer8);
        byte count = 0;
        var earliestSec = float.MaxValue;
        for (var i = 0; i < StackCount && count < 8; i++)
        {
            ref readonly var st = ref GetStack(i);
            if (!world.TryFindActor(st.TargetEntityId, out var target))
                continue;

            slots[count] = new SdkSlotCandidate
            {
                SlotIndex = count,
                AnchorXZ = target.PosXZ,
                CoreRadiusYalms = st.RadiusYalms,
                PairGroupId = (byte)(i + 1),
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true
            };
            count++;
            if (st.ActivationSec < earliestSec)
                earliestSec = st.ActivationSec;
        }

        if (count > 0)
        {
            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = RuleId,
                Mode = SdkSlotAssignmentMode.RoleBalancedPairStack,
                SlotCount = count,
                Slots = slots,
                ResolveAtSec = earliestSec,
                AllowedPartyMask = PartyBitMask.All8
            });
        }
    }
}

/// <summary>
/// 集合分摊（StackTogether）组件：要求指定点名成员彼此靠拢在最大距离带内，输出双边距离带与贴合目标。
/// </summary>
public sealed class StackTogether : EncounterComponent
{
    private ulong _partnerEntityId;
    private ulong _targetEntityId;
    private float _endSec;
    private bool _active;

    /// <summary>构造双人/组内集合组件。</summary>
    public StackTogether(
        EncounterModule module,
        uint iconId,
        float maxRadiusYalms = 3.5f,
        float activationDelaySec = 5f)
        : base(module)
    {
        IconId = iconId;
        MaxRadiusYalms = MathF.Max(0.5f, maxRadiusYalms);
        ActivationDelaySec = MathF.Max(0.5f, activationDelaySec);
    }

    /// <summary>触发集合的头标 ID。</summary>
    public uint IconId { get; }

    /// <summary>允许的最大间距（雅尔姆）。</summary>
    public float MaxRadiusYalms { get; }

    /// <summary>持续秒数。</summary>
    public float ActivationDelaySec { get; }

    /// <summary>手动配置配对集合。</summary>
    public void SetPair(ulong entityA, ulong entityB, float endSec)
    {
        _targetEntityId = entityA;
        _partnerEntityId = entityB;
        _endSec = endSec;
        _active = entityA != 0UL && entityB != 0UL;
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _active = false;
        _targetEntityId = 0UL;
        _partnerEntityId = 0UL;
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (IconId == 0u || iconId != IconId)
            return;

        var id = targetEntityId != 0UL ? targetEntityId : actor.EntityId;
        if (_targetEntityId == 0UL)
        {
            _targetEntityId = id;
            _endSec = nowSec + ActivationDelaySec;
        }
        else if (_partnerEntityId == 0UL && id != _targetEntityId)
        {
            _partnerEntityId = id;
            _endSec = nowSec + ActivationDelaySec;
            _active = true;
        }
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_active && world.NowSec > _endSec + 0.1f)
            Reset();
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        var selfId = world.Player.EntityId;
        ulong otherId;
        if (selfId == _targetEntityId)
            otherId = _partnerEntityId;
        else if (selfId == _partnerEntityId)
            otherId = _targetEntityId;
        else
            return;

        if (!world.TryFindActor(otherId, out var partner))
            return;

        sink.SubmitCoupledBand(new SdkCoupledBandSpec
        {
            RuleId = 6700u ^ IconId,
            Kind = SdkCoupledBandKind.PairDistanceBand,
            PartnerEntityId = otherId,
            AnchorXZ = partner.PosXZ,
            MinDistanceYalms = 0f,
            MaxDistanceYalms = MaxRadiusYalms,
            StartSec = world.NowSec,
            EndSec = _endSec,
            Weight = 6f
        });

        sink.SubmitGoal(new SdkGoalSpec
        {
            Kind = SdkGoalKind.StackOnAlly,
            TargetXZ = partner.PosXZ,
            RadiusYalms = MaxRadiusYalms,
            TargetEntityId = otherId,
            Weight = 6f,
            StartSec = world.NowSec,
            EndSec = _endSec,
            IsMandatory = true
        });
    }
}

/// <summary>
/// 双坦分摊死刑（SharedTankbuster）组件：引导另一坦克靠近分摊、非坦克避开并提交坦克减伤提示。
/// </summary>
public sealed class SharedTankbuster : EncounterComponent
{
    private bool _active;
    private ulong _sourceEntityId;
    private ulong _targetEntityId;
    private float _endSec;

    /// <summary>构造双坦分摊死刑组件。</summary>
    public SharedTankbuster(EncounterModule module, uint actionId, float radiusYalms = 5f)
        : base(module)
    {
        ActionId = actionId;
        RadiusYalms = MathF.Max(1f, radiusYalms);
    }

    /// <summary>双坦死刑动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>分摊影响半径。</summary>
    public float RadiusYalms { get; }

    /// <inheritdoc />
    public override void Reset()
    {
        _active = false;
        _sourceEntityId = 0UL;
        _targetEntityId = 0UL;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != ActionId)
            return;
        _active = true;
        _sourceEntityId = caster.EntityId;
        _targetEntityId = cast.TargetEntityId != 0UL ? cast.TargetEntityId : caster.TargetId;
        _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 5f;
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == ActionId)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active || !world.TryFindActor(_targetEntityId, out var target))
            return;

        if (world.Player.Role == JobRole.Tank)
        {
            if (world.Player.EntityId != _targetEntityId)
            {
                sink.SubmitGoal(new SdkGoalSpec
                {
                    Kind = SdkGoalKind.StackOnAlly,
                    TargetXZ = target.PosXZ,
                    RadiusYalms = RadiusYalms,
                    TargetEntityId = _targetEntityId,
                    Weight = 8f,
                    StartSec = world.NowSec,
                    EndSec = _endSec,
                    IsMandatory = true
                });
            }

            sink.SubmitCombatHint(new SdkCombatHintSpec
            {
                Kind = SdkCombatHintKind.Mitigation,
                SourceEntityId = _sourceEntityId,
                TargetEntityId = _targetEntityId,
                ActionOrStatusId = ActionId,
                TriggerAtSec = _endSec,
                Severity = 5,
                HintCode = "shared_tankbuster"
            });
        }
        else
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(
                target.PosXZ,
                RadiusYalms,
                world.NowSec,
                _endSec,
                SdkHazardCertainty.AllyOwnedDynamic,
                _targetEntityId,
                ActionId,
                dangerWeight: 4f));
        }
    }
}

/// <summary>
/// 直线冲锋分摊（WildCharge）组件：计算施法者至目标的冲锋走廊，引导坦克居前或队员入线分摊、禁入者离轴。
/// </summary>
public sealed class WildCharge : EncounterComponent
{
    private bool _active;
    private ulong _sourceEntityId;
    private ulong _targetEntityId;
    private float _endSec;
    private PartyBitMask _forbiddenMask;

    /// <summary>构造直线冲锋分摊组件。</summary>
    public WildCharge(
        EncounterModule module,
        uint actionId,
        float halfWidthYalms = 3f,
        float fixedLengthYalms = 0f,
        bool tanksInFront = true)
        : base(module)
    {
        ActionId = actionId;
        HalfWidthYalms = MathF.Max(0.5f, halfWidthYalms);
        FixedLengthYalms = MathF.Max(0f, fixedLengthYalms);
        TanksInFront = tanksInFront;
    }

    /// <summary>冲锋动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>冲锋走廊半宽。</summary>
    public float HalfWidthYalms { get; }

    /// <summary>固定长度（0 表示自适应施法者至目标距离）。</summary>
    public float FixedLengthYalms { get; }

    /// <summary>坦克是否应站在直线最前排承伤。</summary>
    public bool TanksInFront { get; }

    /// <summary>显式激活一次直线冲锋分摊。</summary>
    public void Activate(ulong sourceEntityId, ulong targetEntityId, float endSec, PartyBitMask forbiddenMask = default)
    {
        _active = true;
        _sourceEntityId = sourceEntityId;
        _targetEntityId = targetEntityId;
        _endSec = endSec;
        _forbiddenMask = forbiddenMask;
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _active = false;
        _forbiddenMask = PartyBitMask.Empty;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (ActionId != 0u && cast.ActionId == ActionId)
            Activate(caster.EntityId, cast.TargetEntityId, cast.EndSec > nowSec ? cast.EndSec : nowSec + 5f);
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (ActionId != 0u && cast.ActionId == ActionId)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active || !world.TryFindActor(_sourceEntityId, out var src) || !world.TryFindActor(_targetEntityId, out var dst))
            return;

        var delta = dst.PosXZ - src.PosXZ;
        var dist = MathF.Max(1f, delta.Length());
        var dir = delta / dist;
        var length = FixedLengthYalms > 0f ? FixedLengthYalms : dist;
        var facing = SdkMath.FacingFromDirection(dir);

        var forbidden = world.PlayerSlot >= 0 && _forbiddenMask.Has(world.PlayerSlot);
        if (forbidden)
        {
            sink.SubmitHazard(SdkHazardSpec.Rect(
                src.PosXZ,
                facing,
                length,
                HalfWidthYalms,
                world.NowSec,
                _endSec,
                id: ActionId != 0u ? ActionId : 6800u,
                dangerWeight: 4f));
            return;
        }

        // 坦克站在靠前 30% 处挡伤害，其余队友站在 65% 处直线分摊。
        var frac = (TanksInFront && world.Player.Role == JobRole.Tank) ? 0.30f : 0.65f;
        var soakPos = src.PosXZ + (dir * (dist * frac));
        sink.SubmitGoal(new SdkGoalSpec
        {
            Kind = SdkGoalKind.SoakDisk,
            TargetXZ = soakPos,
            RadiusYalms = HalfWidthYalms,
            TargetEntityId = _targetEntityId,
            Weight = 7f,
            StartSec = world.NowSec,
            EndSec = _endSec,
            IsMandatory = true
        });
    }
}
