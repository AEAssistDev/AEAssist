using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
// Contracts 里也有一个同名枚举，这里要的是 MemApi 的那个（与 BardScenarioController 的别名口径一致）。
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.Simulation;

// 按帧回填：`SimulatedCombatWorld` 的这一部分。
public sealed partial class SimulatedCombatWorld
{
    // ── ICombatFrameSnapshotSource ──────────────────────────────────

    public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, _territoryId, _runtimeSessionId);

    // SourceLoss：玩家快照缺失 → 发布器整帧跳过（回调不执行），即"来源整体不可用"的模拟。
    public PlayerSnapshot? ReadPlayer() => _sourceLost ? null : _player.ToSnapshot() with
    {
        // 这几个事实的出处不在玩家记录里：在战斗中属于遭遇，当前目标属于目标快照，读条属于动作机制。
        // 只有一处存它们，帧里的玩家快照是从那一处派生出来的，不是另记一份——读条尤其明显：
        // 帧里的 CastRemainingMs 与 `IMemApiAction.CurrentCastingActionId` 读的是同一个字段。
        InCombat = _encounter.InCombat,
        CurrentTargetObjectId = _currentTarget.ObjectId,
        IsCasting = CastingActionId != 0,
        CastActionId = CastingActionId == 0 ? null : CastingActionId,
        CastRemainingMs = CastRemainingMs,
        Combo = ReadCombo()
    };

    public ComboSnapshot? ReadCombo() => _sourceLost ? null
        : _comboExpiresAtMs > _clock.ElapsedMs && !_player.IsDead
            ? new ComboSnapshot(_comboActionId, _comboExpiresAtMs - _clock.ElapsedMs)
            : default(ComboSnapshot);

    public bool TryReadCurrentTarget(out CurrentTargetSnapshot target)
    {
        target = _currentTarget;
        return !_sourceLost;
    }

    public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count)
    {
        if (_sourceLost || _entityCount > destination.Length)
        {
            count = 0;
            return false;
        }
        for (var index = 0; index < _entityCount; index++)
        {
            var snapshot = _entities[index].Snapshot;
            // 本地玩家那条记录的权威来源是玩家记录，不是实体表：`WorldObjectReader.TryRead` 的玩家支
            // 就是这么答的（`DataId = (uint)player.Job`、分类按在不在队伍里），对象层报的也是它。
            // 场景把玩家铺进实体表时（`BardScenarioController` 就是这么铺的），那条记录自带的 `DataId`
            // 是场景随手写的值——不覆盖的话同一时刻同一个玩家会有两个 `DataId`：
            // 帧的实体分区一个、提交前实时读取一个。弱判据（只比 ObjectId）看不见，而锁定了同一性佐证
            // 之后它会把正常的给自己上 buff 判成 `TargetUnavailable`（实测）。
            destination[index] = snapshot.ObjectId == _player.ObjectId
                ? snapshot with { DataId = (uint)_player.Job, Category = IsPartyMember(snapshot.ObjectId) ? CombatEntityCategory.PartyMember : CombatEntityCategory.Friendly }
                : snapshot;
        }
        count = _entityCount;
        return true;
    }

    public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count)
    {
        if (_sourceLost || _partyCount > destination.Length)
        {
            count = 0;
            return false;
        }
        _party.AsSpan(0, _partyCount).CopyTo(destination);
        count = _partyCount;
        return true;
    }

    public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count)
    {
        if (_sourceLost || _statusCount > destination.Length)
        {
            count = 0;
            return false;
        }
        _statuses.AsSpan(0, _statusCount).CopyTo(destination);
        count = _statusCount;
        return true;
    }

    /// <summary>诊断：按目标 + 状态 id 读剩余毫秒；不改任何状态/顺序。</summary>
    public bool TryGetStatus(uint statusId, uint targetObjectId, out long remainingMs)
    {
        for (var index = 0; index < _statusCount; index++)
        {
            if (_statuses[index].TargetObjectId == targetObjectId && _statuses[index].StatusId == statusId)
            {
                remainingMs = _statuses[index].RemainingMs ?? 0;
                return true;
            }
        }

        remainingMs = 0;
        return false;
    }

    /// <summary>快照只读：按目标 + 状态 id 读 DoT 施加/刷新那一刻锁定的快照倍率；不在场返回 false，不改任何状态。</summary>
    public bool TryGetStatusSnapshotMultiplier(uint statusId, uint targetObjectId, out double multiplier)
    {
        for (var index = 0; index < _statusCount; index++)
        {
            if (_statuses[index].TargetObjectId == targetObjectId && _statuses[index].StatusId == statusId)
            {
                multiplier = _statusRuntimes[index].SnapshotMultiplier;
                return true;
            }
        }

        multiplier = 0;
        return false;
    }

    /// <summary>快照只读：此刻若施加 DoT 会拍下的玩家增伤倍率（与 DamageMultiplierFor 同一入口）；不改任何状态。</summary>
    public float CurrentDamageMultiplierFor(ulong targetObjectId) => DamageMultiplierFor(targetObjectId);

    public bool TryReadGauge(out JobGaugePayload gauge)
    {
        gauge = CurrentGauge;
        return !_sourceLost;
    }

    public bool TryReadEncounter(out EncounterSnapshot encounter)
    {
        // 没有时间轴的跑道继续保持 setup 时的静态 `CombatElapsedMs`（`--ai-run` / `--combat-run`
        // 的零回退依赖它）；一旦装上了时间轴，战斗时长必须逐帧推进，否则窗口/目标 despawn 永远停在
        // setup 那一刻。生产宿主不经过这里，它自己给真实战斗时长。
        var timeline = _schedule.Timeline;
        var hasTimeline = timeline.LengthMs > 0
                          || timeline.Segments.Count > 0
                          || timeline.Targets.Count > 0
                          || timeline.DotBlacklist.Count > 0
                          || timeline.BurstWindows.Count > 0;
        // 时间轴的 t=0 是战斗开始；有 schedule 时从 0 起算，不能把 setup 的“已经打了 10 秒”
        // 再叠上去，否则窗口会整体提前 10 秒。
        encounter = hasTimeline && IsInCombat
            ? _encounter with { CombatElapsedMs = CombatElapsedMs }
            : _encounter;
        return !_sourceLost;
    }

    public bool TryReadUserTargetObservation(out UserTargetObservation observation)
    {
        observation = _observation with { ObservedAtMs = _clock.ElapsedMs };
        return !_sourceLost && _hasObservation;
    }

    // 动作状态分区：每个条目的每个字段都来自声明表 + 复唱组那份状态，一个字也不编。
    // 未声明的动作整条报"读不到"（`Availability.Unavailable`），于是三处口径自然一致：
    // 作者的 `ActionBlockedBy` 报 NotDeclared、`ActionReady` 为 false、宿主 `Freeze` 拿不到 ResolvedId。
    public bool TryCopyActionStates(ReadOnlySpan<ActionSamplerEntry> entries, Span<ActionStateSnapshot> destination, out int count)
    {
        if (_sourceLost || entries.Length > destination.Length)
        {
            count = 0;
            return false;
        }

        count = entries.Length;
        for (var index = 0; index < count; index++)
        {
            var entry = entries[index];
            // 条目种类用的是 catalog 声明的那个字节（与真实适配器同一个判据）：2/3 = 物品/药水，4 = 虚拟动作。
            var kind = (AEAssist4.CombatRoutine.Contracts.ActionKind)entry.Kind;
            destination[index] = kind is AEAssist4.CombatRoutine.Contracts.ActionKind.Item or AEAssist4.CombatRoutine.Contracts.ActionKind.Potion
                ? ReadItemEntry(entry)
                : kind == AEAssist4.CombatRoutine.Contracts.ActionKind.Virtual
                    ? UnavailableEntry(entry)
                    : ReadActionEntry(entry);
        }
        return true;
    }

    private ActionStateSnapshot ReadActionEntry(in ActionSamplerEntry entry)
    {
        // 规范 id 先沿替换链解析到底（真机上 GetAdjustedActionId 也在这一步），再按解析后的 id 查规格。
        var resolved = ResolveActionId(entry.CanonicalId);
        if (!FindSpecById(resolved, out var spec))
            return UnavailableEntry(entry);

        var recast = RecastOf(spec);
        var readyInMs = RecastReadyInMs(spec, recast.ReadyInMs);
        var unlocked = IsLevelEnoughFor(spec);
        // 表里有这条规格 → Availability.Available；等级不够只让 `IsUnlocked` 落 false，不改 Availability。
        // 分辨"未声明"与"等级不够"正是靠 Availability 与这一位一起看（前者是 Unavailable、这一位为 null，
        // 后者是 Available + IsUnlocked false），`ActionBlockedBy` 据此分别报 NotDeclared 与 Locked。
        // 等级判定走 `IsLevelEnoughFor(spec)`：spec 就是上面按 `resolved` 查出来的那一条，不再解析一次 id。
        return new ActionStateSnapshot(entry.Key, Availability.Available, entry.CanonicalId, resolved,
            IsUnlocked: unlocked,
            IsUsable: IsReady(resolved),
            // 总时长是单次复唱（多充能技能报的是单层时长），剩余是"还要多久才能按"，
            // 下一层是"再攒一层要多久"——三个事实各答各的，别互相顶替。
            CooldownDurationMs: recast.PerChargeMs,
            CooldownRemainingMs: readyInMs,
            CurrentCharges: recast.Charges,
            MaximumCharges: spec.Charges,
            NextChargeRemainingMs: recast.NextChargeInMs,
            CastTimeMs: EffectiveCastMs(spec),
            AnimationLockMs: (long)Math.Max(0f, _animationLockMs),
            RecastGroup: spec.RecastGroup,
            RangeYalms: spec.RangeYalms,
            TargetCompatibility: (ActionTargetCompatibility)entry.TargetCompatibility,
            IsOffCooldown: readyInMs <= 0,
            IsResourceSufficient: _player.CurrentMp >= ResourceCostOf(spec))
        {
            NativeAcceptedTargetObjectId = entry.TargetCompatibility == (byte)ActionTargetCompatibility.Hostile
                && unlocked && CurrentTargetObjectId is { } targetId
                && TryGetEntity(targetId, out var entity)
                && entity.Snapshot is { Category: CombatEntityCategory.Friendly, IsTargetable: true, IsDead: false }
                && TryReadActionUsableOnTarget(targetId, resolved, out var accepted) && accepted
                ? targetId : null
        };
    }

    // 物品/药水条目：动作表里没有它们，它们只有"背包持有 + 道具复唱"两个事实（与真实适配器同一形状）。
    // 药水条目声明的 CanonicalId 是 0，含义是"物品 id 由宿主按插件配置解析"——模拟环境里没有这份
    // 配置，所以由 `SetPotionItemId` 顶替；解析不出就报 null，作者侧 ActionReady 自然为 false，
    // 失败结果是"不吃药"而不是"吃错药"。
    private ActionStateSnapshot ReadItemEntry(in ActionSamplerEntry entry)
    {
        var itemId = entry.CanonicalId == 0 ? _potionItemId : entry.CanonicalId;
        if (itemId == 0 || !TryFindSpec(itemId, out var spec)
            || spec.Kind is not (SimulatedActionKind.Item or SimulatedActionKind.Potion))
            return UnavailableEntry(entry);

        var read = ReadItemState(itemId);
        return new ActionStateSnapshot(entry.Key, Availability.Available, entry.CanonicalId, itemId,
            IsUnlocked: read.Owned,
            IsUsable: read.Owned && read.RecastRemainingMs <= 0,
            CooldownDurationMs: (long)Math.Max(0, read.RecastTotalMs),
            CooldownRemainingMs: (long)read.RecastRemainingMs,
            CurrentCharges: null,
            MaximumCharges: null,
            NextChargeRemainingMs: null,
            CastTimeMs: null,
            // 动画锁报当前运行锁（与上面动作条目同一来源 `_animationLockMs`）：药水的 1500ms 锁
            // 是世界的可信事实，报 null 会把"喝药占手"从帧上抹掉。与生产适配器有一处已知分歧：
            // 真实来源的道具条目恒报 null（`MemApiCombatFrameSnapshotSource.cs:327`，真机的道具锁
            // 没有独立读数）；模拟世界知道自己锁了多少，就照实报。
            AnimationLockMs: (long)Math.Max(0f, _animationLockMs),
            RecastGroup: null,
            RangeYalms: null,
            TargetCompatibility: (ActionTargetCompatibility)entry.TargetCompatibility);
    }

    // "读不到"这一档的形状与真实适配器给虚拟动作的那一条完全一致：键与规范 id 保留，其余事实全空。
    private static ActionStateSnapshot UnavailableEntry(in ActionSamplerEntry entry) =>
        new(entry.Key, Availability.Unavailable, entry.CanonicalId, null, null, null, null, null, null,
            null, null, null, null, null, null, (ActionTargetCompatibility)entry.TargetCompatibility);

    // 与真实适配器同一套形状：动作序号推进 = 这个窗口用掉了一个动作。
    // SourceLoss 场景整帧来源不可用，事件批也照实报 Unavailable，不填乐观默认值。
    public int CopyEvents(long startExclusiveMs, long endInclusiveMs, Span<CombatEvent> destination, out EventLoss loss)
    {
        if (_sourceLost)
        {
            loss = new(EventLossKind.Unavailable, "simulated source loss");
            return 0;
        }

        var read = ReadActionSequence();
        if (read.Advanced && read.ActionId != 0)
            _pendingAction = new CombatEvent(CombatEventKind.RequestAccepted, _player.ObjectId, read.ActionId, endInclusiveMs, ActionSequenceEventOrdinal, read.Sequence);

        loss = new(EventLossKind.Complete, null);
        if (_pendingAction is not { } pending || destination.IsEmpty)
            return 0;

        destination[0] = pending;
        return 1;
    }

    // 与真实适配器同形状：帧确实发布出去才清待投递事件，跳帧时下帧重发。
    // CopyEvents 在"本帧要不要跳帧"之前就会被调用，这里若在读取时就消费掉事件，一次来源抖动就永久丢一次确认。
    public void OnPublished() => _pendingAction = null;
}

