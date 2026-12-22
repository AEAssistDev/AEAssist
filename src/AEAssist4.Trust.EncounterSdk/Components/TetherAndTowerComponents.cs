using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust.EncounterSdk.Components;

/// <summary>
/// 单个踩塔/陨石圆盘规约（值类型）。
/// </summary>
public readonly struct TowerSpec
{
    /// <summary>塔中心 XZ 坐标。</summary>
    public Vector2 PosXZ { get; init; }

    /// <summary>塔判定半径（雅尔姆）。</summary>
    public float RadiusYalms { get; init; }

    /// <summary>最小踩塔人数。</summary>
    public int MinSoakers { get; init; }

    /// <summary>最大踩塔人数。</summary>
    public int MaxSoakers { get; init; }

    /// <summary>禁止踩该塔的小队成员位掩码。</summary>
    public PartyBitMask ForbiddenSoakers { get; init; }

    /// <summary>判定结算时刻（秒）。</summary>
    public float ResolveAtSec { get; init; }
}

/// <summary>
/// 踩塔（Towers）组件：管理最多 16 座并发塔，向允许成员提交 <see cref="SdkSlotAssignmentSpec"/> 与 <see cref="SdkGoalKind.SoakDisk"/>，向禁止成员提交危险避让。
/// </summary>
public sealed class Towers : EncounterComponent
{
    /// <summary>最大并发塔数。</summary>
    public const int MaxTowers = 16;

    private readonly TowerSpec[] _towers = new TowerSpec[MaxTowers];
    private int _count;

    /// <summary>构造踩塔机制组件。</summary>
    public Towers(
        EncounterModule module,
        uint actionId = 0u,
        float defaultRadiusYalms = 3f,
        int defaultMinSoakers = 1,
        int defaultMaxSoakers = 1)
        : base(module)
    {
        ActionId = actionId;
        DefaultRadiusYalms = MathF.Max(0.5f, defaultRadiusYalms);
        DefaultMinSoakers = Math.Max(1, defaultMinSoakers);
        DefaultMaxSoakers = Math.Max(DefaultMinSoakers, defaultMaxSoakers);
    }

    /// <summary>关联技能动作 ID。</summary>
    public uint ActionId { get; }

    /// <summary>默认塔半径。</summary>
    public float DefaultRadiusYalms { get; }

    /// <summary>默认最小人数。</summary>
    public int DefaultMinSoakers { get; }

    /// <summary>默认最大人数。</summary>
    public int DefaultMaxSoakers { get; }

    /// <summary>当前活跃塔数量。</summary>
    public int TowerCount => _count;

    /// <summary>显式添加一座塔。</summary>
    public bool AddTower(in TowerSpec tower)
    {
        if (_count >= MaxTowers)
            return false;
        _towers[_count++] = tower;
        return true;
    }

    /// <summary>清空全部活跃塔。</summary>
    public void ClearTowers()
    {
        Array.Clear(_towers, 0, _count);
        _count = 0;
    }

    /// <inheritdoc />
    public override void Reset() => ClearTowers();

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (ActionId == 0u || cast.ActionId != ActionId)
            return;
        var pos = cast.LocationXZ.LengthSquared() > 1e-4f ? cast.LocationXZ : caster.PosXZ;
        AddTower(new TowerSpec
        {
            PosXZ = pos,
            RadiusYalms = DefaultRadiusYalms,
            MinSoakers = DefaultMinSoakers,
            MaxSoakers = DefaultMaxSoakers,
            ResolveAtSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 6f
        });
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (ActionId != 0u && cast.ActionId == ActionId)
            ClearTowers();
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec > _towers[i].ResolveAtSec + 0.15f)
            {
                var remaining = _count - i - 1;
                if (remaining > 0)
                    Array.Copy(_towers, i + 1, _towers, i, remaining);
                _towers[--_count] = default;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_count == 0)
            return;

        var selfSlot = world.PlayerSlot;
        var slots = default(SdkSlotBuffer8);
        byte slotCount = 0;
        var earliestSec = float.MaxValue;
        var nearestIdx = -1;
        var nearestDistSq = float.MaxValue;

        for (var i = 0; i < _count; i++)
        {
            ref readonly var tower = ref _towers[i];
            var forbidden = selfSlot >= 0 && tower.ForbiddenSoakers.Has(selfSlot);

            if (forbidden)
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(
                    tower.PosXZ,
                    tower.RadiusYalms,
                    world.NowSec,
                    tower.ResolveAtSec,
                    id: (uint)(7000 + i),
                    dangerWeight: 5f));
                continue;
            }

            if (slotCount < 8)
            {
                slots[slotCount] = new SdkSlotCandidate
                {
                    SlotIndex = slotCount,
                    AnchorXZ = tower.PosXZ,
                    CoreRadiusYalms = tower.RadiusYalms,
                    AllowedPositions = PartyPositionMask.All,
                    IsVitalSlot = true
                };
                slotCount++;
            }

            if (tower.ResolveAtSec < earliestSec)
                earliestSec = tower.ResolveAtSec;

            var dSq = Vector2.DistanceSquared(world.Player.PosXZ, tower.PosXZ);
            if (dSq < nearestDistSq)
            {
                nearestDistSq = dSq;
                nearestIdx = i;
            }
        }

        if (slotCount > 0)
        {
            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = ActionId != 0u ? ActionId : 7000u,
                Mode = SdkSlotAssignmentMode.PriorityQueue,
                SlotCount = slotCount,
                Slots = slots,
                ResolveAtSec = earliestSec,
                AllowedPartyMask = PartyBitMask.All8
            });
        }

        if (nearestIdx >= 0)
        {
            ref readonly var chosen = ref _towers[nearestIdx];
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.SoakDisk,
                TargetXZ = chosen.PosXZ,
                RadiusYalms = chosen.RadiusYalms,
                Weight = 7f,
                StartSec = world.NowSec,
                EndSec = chosen.ResolveAtSec,
                IsMandatory = true
            });
        }
    }
}

/// <summary>
/// 通用连线（Tethers）组件：追踪指定 <see cref="TetherId"/> 的实体连线，支持拉远衰减/距离带与雷达连线渲染。
/// </summary>
public sealed class Tethers : EncounterComponent
{
    /// <summary>最大并发连线槽位数。</summary>
    public const int MaxTethers = 16;

    private struct TetherEntry
    {
        public ulong SourceEntityId;
        public ulong TargetEntityId;
        public float CreatedAtSec;
    }

    private readonly TetherEntry[] _entries = new TetherEntry[MaxTethers];
    private int _count;

    /// <summary>构造连线机制组件。</summary>
    public Tethers(
        EncounterModule module,
        uint tetherId,
        float minStretchDistanceYalms = 0f,
        float maxDistanceYalms = 0f,
        float durationSec = 10f)
        : base(module)
    {
        TetherId = tetherId;
        MinStretchDistanceYalms = MathF.Max(0f, minStretchDistanceYalms);
        MaxDistanceYalms = MathF.Max(0f, maxDistanceYalms);
        DurationSec = MathF.Max(1f, durationSec);
    }

    /// <summary>监听的连线 ID。</summary>
    public uint TetherId { get; }

    /// <summary>要求拉开的最小安全距离（雅尔姆）。</summary>
    public float MinStretchDistanceYalms { get; }

    /// <summary>允许的最大距离（0 表示无上限）。</summary>
    public float MaxDistanceYalms { get; }

    /// <summary>连线默认超时秒数。</summary>
    public float DurationSec { get; }

    /// <summary>当前活跃连线数。</summary>
    public int ActiveTetherCount => _count;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_entries, 0, _count);
        _count = 0;
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId != TetherId || _count >= MaxTethers)
            return;

        for (var i = 0; i < _count; i++)
        {
            if (_entries[i].SourceEntityId == source.EntityId)
            {
                _entries[i].TargetEntityId = tether.TargetEntityId;
                _entries[i].CreatedAtSec = nowSec;
                return;
            }
        }

        _entries[_count++] = new TetherEntry
        {
            SourceEntityId = source.EntityId,
            TargetEntityId = tether.TargetEntityId,
            CreatedAtSec = nowSec
        };
    }

    /// <inheritdoc />
    public override void OnUntethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId != 0u && tether.TetherId != TetherId)
            return;

        for (var i = _count - 1; i >= 0; i--)
        {
            if (_entries[i].SourceEntityId == source.EntityId)
            {
                var remaining = _count - i - 1;
                if (remaining > 0)
                    Array.Copy(_entries, i + 1, _entries, i, remaining);
                _entries[--_count] = default;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            ref readonly var entry = ref _entries[i];
            if (!world.TryFindActor(entry.SourceEntityId, out var src) ||
                !world.TryFindActor(entry.TargetEntityId, out var dst))
                continue;

            sink.SubmitRadarMarker(new SdkRadarMarkerSpec
            {
                Id = (uint)(7100 + i),
                Kind = SdkRadarMarkerKind.LineLink,
                PosXZ = src.PosXZ,
                SecondaryXZ = dst.PosXZ,
                Label = "TETHER"
            });

            var selfId = world.Player.EntityId;
            if (selfId != entry.SourceEntityId && selfId != entry.TargetEntityId)
                continue;

            var partner = selfId == entry.SourceEntityId ? dst : src;
            if (MinStretchDistanceYalms > 0f || MaxDistanceYalms > 0f)
            {
                sink.SubmitCoupledBand(new SdkCoupledBandSpec
                {
                    RuleId = 7100u ^ TetherId,
                    Kind = SdkCoupledBandKind.PairDistanceBand,
                    PartnerEntityId = partner.EntityId,
                    AnchorXZ = partner.PosXZ,
                    MinDistanceYalms = MinStretchDistanceYalms,
                    MaxDistanceYalms = MaxDistanceYalms,
                    StartSec = entry.CreatedAtSec,
                    EndSec = entry.CreatedAtSec + DurationSec,
                    Weight = 6f
                });
            }
        }
    }
}

/// <summary>
/// 玩家锁链拉断（Chains）组件：监听双人锁链连线，输出最小拉断距离带与远离目标。
/// </summary>
public sealed class Chains : EncounterComponent
{
    /// <summary>最大锁链数。</summary>
    public const int MaxChains = 8;

    private struct ChainEntry
    {
        public ulong SourceEntityId;
        public ulong TargetEntityId;
        public float CreatedAtSec;
    }

    private readonly ChainEntry[] _chains = new ChainEntry[MaxChains];
    private int _count;

    /// <summary>构造拉断锁链组件。</summary>
    public Chains(
        EncounterModule module,
        uint tetherId,
        float breakDistanceYalms = 20f,
        float durationSec = 8f)
        : base(module)
    {
        TetherId = tetherId;
        BreakDistanceYalms = MathF.Max(2f, breakDistanceYalms);
        DurationSec = MathF.Max(1f, durationSec);
    }

    /// <summary>锁链连线 ID。</summary>
    public uint TetherId { get; }

    /// <summary>拉断所需最小距离（雅尔姆）。</summary>
    public float BreakDistanceYalms { get; }

    /// <summary>锁链持续秒数。</summary>
    public float DurationSec { get; }

    /// <summary>当前活跃锁链数。</summary>
    public int ActiveChainCount => _count;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_chains, 0, _count);
        _count = 0;
    }

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId != TetherId || _count >= MaxChains)
            return;

        _chains[_count++] = new ChainEntry
        {
            SourceEntityId = source.EntityId,
            TargetEntityId = tether.TargetEntityId,
            CreatedAtSec = nowSec
        };
    }

    /// <inheritdoc />
    public override void OnUntethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId != 0u && tether.TetherId != TetherId)
            return;

        for (var i = _count - 1; i >= 0; i--)
        {
            if (_chains[i].SourceEntityId == source.EntityId)
            {
                var remaining = _count - i - 1;
                if (remaining > 0)
                    Array.Copy(_chains, i + 1, _chains, i, remaining);
                _chains[--_count] = default;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var selfId = world.Player.EntityId;
        for (var i = 0; i < _count; i++)
        {
            ref readonly var chain = ref _chains[i];
            if (!world.TryFindActor(chain.SourceEntityId, out var src) ||
                !world.TryFindActor(chain.TargetEntityId, out var dst))
                continue;

            sink.SubmitRadarMarker(new SdkRadarMarkerSpec
            {
                Id = (uint)(7200 + i),
                Kind = SdkRadarMarkerKind.LineLink,
                PosXZ = src.PosXZ,
                SecondaryXZ = dst.PosXZ,
                Label = "CHAIN"
            });

            if (selfId != chain.SourceEntityId && selfId != chain.TargetEntityId)
                continue;

            var partner = selfId == chain.SourceEntityId ? dst : src;
            sink.SubmitCoupledBand(new SdkCoupledBandSpec
            {
                RuleId = 7200u ^ TetherId,
                Kind = SdkCoupledBandKind.PairDistanceBand,
                PartnerEntityId = partner.EntityId,
                AnchorXZ = partner.PosXZ,
                MinDistanceYalms = BreakDistanceYalms,
                MaxDistanceYalms = 0f,
                StartSec = chain.CreatedAtSec,
                EndSec = chain.CreatedAtSec + DurationSec,
                Weight = 8f
            });

            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.StayOutside,
                TargetXZ = partner.PosXZ,
                RadiusYalms = BreakDistanceYalms,
                TargetEntityId = partner.EntityId,
                Weight = 8f,
                StartSec = chain.CreatedAtSec,
                EndSec = chain.CreatedAtSec + DurationSec,
                IsMandatory = true
            });
        }
    }
}

/// <summary>
/// 坦克换仇（TankSwap）组件：在死刑咏唱或主坦易伤达到指定层数时输出 <see cref="SdkCombatHintKind.TankSwap"/> 提示。
/// </summary>
public sealed class TankSwap : EncounterComponent
{
    private bool _swapRequired;
    private ulong _sourceEntityId;
    private ulong _currentTankEntityId;
    private float _triggerAtSec;

    /// <summary>构造坦克换仇组件。</summary>
    public TankSwap(
        EncounterModule module,
        uint tankbusterActionId = 0u,
        uint vulnStatusId = 0u,
        byte minVulnStacks = 1)
        : base(module)
    {
        TankbusterActionId = tankbusterActionId;
        VulnStatusId = vulnStatusId;
        MinVulnStacks = Math.Max((byte)1, minVulnStacks);
    }

    /// <summary>触发换仇的死刑动作 ID。</summary>
    public uint TankbusterActionId { get; }

    /// <summary>触发换仇的易伤状态 ID。</summary>
    public uint VulnStatusId { get; }

    /// <summary>触发换仇的最小易伤层数。</summary>
    public byte MinVulnStacks { get; }

    /// <summary>当前是否需要换仇。</summary>
    public bool SwapRequired => _swapRequired;

    /// <inheritdoc />
    public override void Reset()
    {
        _swapRequired = false;
        _sourceEntityId = 0UL;
        _currentTankEntityId = 0UL;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (TankbusterActionId != 0u && cast.ActionId == TankbusterActionId)
        {
            _swapRequired = true;
            _sourceEntityId = caster.EntityId;
            _currentTankEntityId = cast.TargetEntityId != 0UL ? cast.TargetEntityId : caster.TargetId;
            _triggerAtSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4f;
        }
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (VulnStatusId != 0u && status.StatusId == VulnStatusId && status.Stacks >= MinVulnStacks)
        {
            _swapRequired = true;
            _currentTankEntityId = actor.EntityId;
            _triggerAtSec = nowSec;
        }
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (VulnStatusId != 0u && status.StatusId == VulnStatusId && actor.EntityId == _currentTankEntityId)
            _swapRequired = false;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        if (_swapRequired && world.HasPrimaryBoss &&
            _currentTankEntityId != 0UL &&
            world.PrimaryBoss.TargetId != 0UL &&
            world.PrimaryBoss.TargetId != _currentTankEntityId)
        {
            _swapRequired = false;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_swapRequired || world.Player.Role != JobRole.Tank)
            return;

        sink.SubmitCombatHint(new SdkCombatHintSpec
        {
            Kind = SdkCombatHintKind.TankSwap,
            SourceEntityId = _sourceEntityId,
            TargetEntityId = _currentTankEntityId,
            ActionOrStatusId = TankbusterActionId != 0u ? TankbusterActionId : VulnStatusId,
            TriggerAtSec = _triggerAtSec,
            Severity = 5,
            HintCode = "tank_swap"
        });
    }
}
