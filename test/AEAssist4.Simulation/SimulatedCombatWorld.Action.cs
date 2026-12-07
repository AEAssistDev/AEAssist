using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
// Contracts 里也有一个同名枚举，这里要的是 MemApi 的那个（与 BardScenarioController 的别名口径一致）。
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.Simulation;

// 动作可用性读数与提交：`SimulatedCombatWorld` 的这一部分。
public sealed partial class SimulatedCombatWorld
{
    // 就绪 = 复唱转好 + 资源够 + 不在动画锁里 + 没在读条 + 等级够 + 前提满足
    // （前四项是最初的形状，后两项是追加的，追加只发生在末尾）。
    //
    // 真实适配器的 `IsReady` 是 `GetActionStatus(...) == 0`——一个把冷却、资源、目标合法性、动画锁、
    // 移动、沉默全都算进去的 catch-all（`MemApiAction.cs:50-54`）。那个 catch-all 本身就蕴含"已经学会了"，
    // 所以等级这一项要折进来，不然模拟器会报一个低等级下永远打不出去的"就绪"。
    // 前提同理：那是"这个技能现在能不能放"的一类事实，属于同一个 catch-all 的语义范围。
    // 世界没有属性/状态数据，算不出 catch-all 的其余项，但它能算的这几项都要算上：少了动画锁与读条，
    // `IsReady` 会在自己刚放完一发之后立刻说"还能放"，那正是"同一个问题两个环境两个答案"。
    // 反过来要留意：`IsUnlocked`/`IsLevelEnough` 在这个环境里都由"表里有没有 + 等级够不够"决定，
    // 而不像真机上那样是两个彼此独立的读数——这个落差记在 `AGENTS.md` 里。
    //
    // 前提走 `PreconditionsMet` 这一个函数，与 `TryUseAction` 的是同一份实现——两处各判一遍就是
    // 两个可能不同的答案。
    //
    // 最前面那一位是时间轴窗口（锁行动）：真机上它对应"玩家整个被按住"，`GetActionStatus` 对所有动作
    // 都不是 0。排在所有读数之前是有意的——被锁的时候连"就绪"这个概念都不成立。
    public bool IsReady(uint spellId) =>
        !IsPlayerActionLocked
        && TryFindSpec(spellId, out var spec)
        && RecastReadyInMs(spec) <= 0
        && _animationLockMs <= 0f
        && _castingActionId == 0
        && _player.CurrentMp >= ResourceCostOf(spec)
        && IsLevelEnoughFor(spec)
        && PreconditionsMet(spec, out _);

    // GCD 的两个读数就是 GCD 复唱组自己的读数（真实适配器也是这么读的：GetRecastTimeForGroup(57) 与
    // GetRecastGroupDetail(57)->Elapsed）。一组还没被碰过时报"_gcdDurationMs / 剩余 0"。
    public float GetGCDDurationMs() => GroupRecast(_timing.GcdRecastGroup) is { } state
        ? state.PerChargeMs
        : _gcdDurationMs;

    public float GetRemainingGCDMs() => GroupRecast(_timing.GcdRecastGroup) is { } state
        ? MathF.Max(0f, state.ReadyInMs)
        : 0f;

    public float GetCooldownMs(uint spellId) => TryFindSpec(spellId, out var spec)
        ? RecastReadyInMs(spec)
        : UnavailableDurationMs;

    public float GetNextChargeMs(uint spellId) => TryFindSpec(spellId, out var spec)
        ? RecastOf(spec).NextChargeInMs
        : UnavailableDurationMs;

    // 单次复唱时长（不是剩余）。多充能技能报的是单层时长，不是攒满一条的时间。
    // GCD 优先读复唱组里那条已经落定的 `PerChargeMs`：它是在"用掉一层"之前按当时的 Repertoire
    // 算出来的；事后 Repertoire 变了不能把这一发的总时长重算成另一个数。
    public TimeSpan GetRecastTime(uint spellId)
    {
        if (!TryFindSpec(spellId, out var spec))
            return TimeSpan.Zero;
        if (spec.Kind == SimulatedActionKind.Gcd && !spec.UsesAdditionalGlobalCooldown
            && GroupRecast(_timing.GcdRecastGroup) is { } state && state.ReadyInMs > 0)
            return TimeSpan.FromMilliseconds(state.PerChargeMs);
        return TimeSpan.FromMilliseconds(PerChargeOf(spec));
    }

    public uint CurrentCharges(uint spellId) => TryFindSpec(spellId, out var spec) ? RecastOf(spec).Charges : 0u;

    public int MaxCharges(uint spellId) => TryFindSpec(spellId, out var spec) ? spec.Charges : 0;

    public uint CheckActionChange(uint spellId) => ResolveActionId(spellId);

    public ActionRangeCheck CheckActionRange(uint spellId, ResolvedActionTarget frozenTarget)
    {
        // 地面指向动作：坐标是玩家自己瞄的，射程由游戏在真正施加时夹取——模拟环境里同样不判，
        // 与真实适配器一致（它也在这一支直接返回 Ok）。
        if (frozenTarget.Kind == ResolvedActionTargetKind.Location)
            return ActionRangeCheck.Ok;
        // 未声明这一档和真实适配器里"Action 表查不到这一行"是同一件事，都报 TargetUnresolved。
        if (!TryFindSpec(spellId, out var spec))
            return ActionRangeCheck.TargetUnresolved;
        if (!TryReadLiveEntity(frozenTarget.ObjectId, out var entity) || entity.PositionYalms is not { } position)
            return ActionRangeCheck.TargetUnresolved;

        // 几何只算到"够不够远"这一档，不扣碰撞箱半径：先判超距，再判声明过的视线阻挡
        // （真机上这两件事由 `GetActionInRangeOrLoS` 分别报 566 / 562）。
        if (Vector3.Distance(_player.PositionYalms, position) > spec.RangeYalms)
            return ActionRangeCheck.OutOfRange;
        return IsLineOfSightBlocked(frozenTarget.ObjectId)
            ? ActionRangeCheck.LineOfSightBlocked
            : ActionRangeCheck.Ok;
    }

    public float GetActionRange(uint spellId) => TryFindSpec(spellId, out var spec) ? spec.RangeYalms : 0f;

    public ushort? RecastGroup(uint spellId) => TryFindSpec(spellId, out var spec) ? spec.RecastGroup : null;

    public uint CurrentCastingActionId() => _castingActionId;

    public long GetCastTimeMs(uint spellId) => TryFindSpec(spellId, out var spec) ? EffectiveCastMs(spec) : 0;

    // 读条时间吃两层：满级咏唱速度倍率 × 量谱动作速度倍率（诗人 Repertoire 的官方口径同时覆盖
    // weaponskill/spell 的 cast 与 recast）。
    private long EffectiveCastMs(in SimulatedActionSpec spec)
    {
        if (spec.CastMs <= 0 || HasActionStatus(spec.InstantCastStatus))
            return 0;
        var castMs = Math.Max(1, (long)(spec.CastMs * _spellSpeedMultiplier * ActionSpeedMultiplier));
        return Math.Max(0, _simulationHooks?.AdjustCastMs(spec.ActionId, castMs, HookWorldView) ?? castMs);
    }

    private bool HasActionStatus(uint id) => id != 0 && IndexOfOwnedStatus(id) >= 0;

    private uint ResourceCostOf(in SimulatedActionSpec spec) => HasActionStatus(spec.FreeResourceStatus) ? 0 : spec.ResourceCost;

    private void RestoreMp(long amount) =>
        _player = _player with { CurrentMp = ClampHp(_player.CurrentMp + amount, _player.MaxMp) };

    /// <summary>
    /// 提交一个动作。校验全过才改状态：任何一条不过都是一个字段都不改，并返回带原因的失败——
    /// "什么都没做但报成功"会让调用方以为发出去了，那是最坏的一种模拟。
    ///
    /// <para>
    /// 冷却还差一点（在 <see cref="QueueWindowMs"/> 以内）时接受并排进队列，到点再真正放出来，
    /// 与游戏的动作队列同一条语义——真机的 `UseAction` 在这个窗口里返回 true 而不是 false。
    /// 详见 <c>SimulatedCombatWorld.Queue.cs</c>。
    /// </para>
    /// </summary>
    public ActionUseResult TryUseAction(uint actionId, ActionKind actionKind, ResolvedActionTarget target) =>
        TryUseActionCore(actionId, actionKind, target, allowQueue: true);

    // 提交的实现。`allowQueue` 只在"从队列放出来"那条路径上为 false——否则放出来的那一发若仍差一点
    // 时间，会把自己重新排进队列，于是同一个动作永远在队列里打转、一次也不落地。
    private ActionUseResult TryUseActionCore(
        uint actionId, ActionKind actionKind, ResolvedActionTarget target, bool allowQueue)
    {
        // 来源整体不可用 = 环境没起来，与"这个动作没声明"分开报，调用方才能分辨是哪一类问题。
        if (_sourceLost)
            return Fail(actionId, ActionUseFailureKind.ActionManagerUnavailable, "simulated source loss");

        // 锁行动：真机上这一发连按键都发不出去（不是"发了被拒"）。报在技能表之前，因为它与
        // "这个动作认不认识"无关——被锁的时候所有动作都同一个答案。
        if (IsPlayerActionLocked)
            return Fail(actionId, ActionUseFailureKind.UseActionFailed, "玩家被锁行动（时间轴窗口）");

        // ── ① 校验 ──
        if (!TryFindSpec(actionId, out var spec))
            return Fail(actionId, ActionUseFailureKind.UseActionFailed, $"动作 {actionId} 不在模拟世界的技能表里");

        // 提交时说的种类要与声明的一致（宿主给的是 intent 的种类，声明是世界这边的真相）。
        // 对不上说明场景把某一个动作声明错了类别，当场报出来比照着一个错的走强。
        var itemPath = actionKind is ActionKind.Item or ActionKind.Potion;
        if (itemPath != (spec.Kind is SimulatedActionKind.Item or SimulatedActionKind.Potion))
            return Fail(actionId, ActionUseFailureKind.UseActionFailed, $"动作 {actionId} 的类别与声明不符");

        // 等级与前提在通用的 `IsReady` 之前单独判一次，为的是让 `LastFailureReason` 指名道姓：
        // 只靠 `IsReady` 返回 false，拒绝原因会是笼统的"不就绪"，推演跑红时没人能立刻看出是等级挡的还是
        // 前提挡的。判据仍与 `IsReady` 共用同一份实现（等级走 `IsLevelEnoughFor`，前提走 `PreconditionsMet`），
        // 这里只是把"哪一项没过"多报一句——不是第二套判定。
        if (!IsLevelEnoughFor(spec))
            return Fail(actionId, ActionUseFailureKind.UseActionFailed,
                $"动作 {actionId} 等级不够：需要 {spec.Level}，当前 {EffectivePlayerLevel}");
        if (!PreconditionsMet(spec, out var unmet, out var rejectedByHook))
            return Fail(actionId, ActionUseFailureKind.UseActionFailed,
                rejectedByHook ? $"动作 {actionId} 职业模拟条件不满足" : $"动作 {actionId} 前提不满足：{Describe(unmet)}");

        // 资源不随时间变化，不能靠排队绕过：不够就是失败，排进去只会在放出来那一刻再失败一次，
        // 而宿主那时已经收到过"成功"，它不会再等一个它没预期的失败。
        var mpCost = ResourceCostOf(spec);
        if (_player.CurrentMp < mpCost)
            return Fail(actionId, ActionUseFailureKind.UseActionFailed, $"动作 {actionId} 当前不就绪");

        if (!TryValidateTarget(spec, target, out var targetFailure))
            return Fail(actionId, ActionUseFailureKind.TargetResolutionFailed, targetFailure);

        // 状态挂载点：按对象解析出来的目标就是它自己；地面指向的提交没有对象，落到玩家身上。
        var statusTarget = target.Kind == ResolvedActionTargetKind.ObjectId ? target.ObjectId : _player.ObjectId;

        // DoT 黑名单是目标数据（时间轴的 `dotBlacklist`），必须在改状态之前拒绝：
        // 先扣复唱、再静默不挂 DoT 会让调用方以为这一发成立，而实际什么都没铺。
        // 只挡"挂到目标身上的、有跳伤的"状态；自身 buff 与纯 debuff 不受影响。
        // 排队路径也先过它：排进去再在放出来那一刻才失败，等于让宿主先收到"成功"再收到一个它没预期的失败。
        if (BlockedDotStatusId(spec, statusTarget) is var blockedStatusId && blockedStatusId != 0)
            return Fail(actionId, ActionUseFailureKind.TargetResolutionFailed,
                $"目标 {statusTarget} 在 DoT 黑名单里，不能施加 {blockedStatusId}");

        // 时间上还差多少才放得出来。冷却没好不再一律拒绝：游戏的动作队列在
        // ≤ `QueueWindowMs` 的窗口里会接受这一发、等冷却归零那一刻再放出来，
        // 真机的 `UseAction` 在这个窗口里返回 true。窗口外仍是硬拒。
        var waitMs = UsableInMs(spec);
        if (waitMs > 0)
        {
            if (!allowQueue || waitMs > QueueWindowMs)
                return Fail(actionId, ActionUseFailureKind.UseActionFailed, $"动作 {actionId} 当前不就绪");
            // 每条车道各一格：再投一个同车道、需要等待的动作拒绝而不是顶掉。顶掉会让
            // "日志里明明打出去了"变成无声的丢失，重放读数偏小且没有任何断言会红。
            // 另一条车道不受影响——GCD 排着队时 oGCD 照样能穿进去打，那就是编织。
            if (HasQueuedOn(spec.Kind))
            {
                return Fail(actionId, ActionUseFailureKind.UseActionFailed,
                    $"动作 {actionId} 当前不就绪：{spec.Kind} 车道上已有一发 {PeekQueuedOn(spec.Kind).ActionId} 在等");
            }

            Enqueue(actionId, actionKind, in spec, target, waitMs);
            return ActionUseResult.Success;
        }

        var castGauge = CurrentGauge;
        var useOrdinal = StorageSlotOf(spec, out var useSlot) ? _usedActionCounts[useSlot] + 1 : 1;
        var weaponUseOrdinal = spec.Kind == SimulatedActionKind.Gcd ? _weaponUseCount + 1 : 0;
        var appliedStatuses = spec.AppliedStatuses;
        var appliedStatusCount = appliedStatuses?.Count ?? 0;
        Span<bool> procAllowed = appliedStatusCount <= ProcBitmapInline
            ? stackalloc bool[ProcBitmapInline] : new bool[appliedStatusCount];
        Span<ulong> statusHosts = stackalloc ulong[_entityCount + 1];

        // 范围状态必须整批放得下；在扣充能、启动 GCD 或改量谱之前预检，不能半途失败。
        // proc 只裁决一次，施加时复用结果；条件始终读取本次动作开始时的量谱。
        if (appliedStatuses is not null)
        {
            var newStatuses = 0;
            for (var index = 0; index < appliedStatusCount; index++)
            {
                var status = appliedStatuses[index];
                procAllowed[index] = ProcAllows(actionId, status, useOrdinal, weaponUseOrdinal);
                var hostCount = CopyActionStatusHosts(spec, status, statusTarget, statusHosts);
                for (var hostIndex = 0; hostIndex < hostCount; hostIndex++)
                {
                    var statusHost = statusHosts[hostIndex];
                    if (!ShouldApplyStatus(status, statusHost, procAllowed[index], castGauge))
                        continue;
                    if (IndexOfStatus(_statuses, _statusCount, statusHost, status.StatusId) < 0)
                        newStatuses++;
                    if (!CanApplyStatus(statusHost, status) || _statusCount + newStatuses > _statuses.Length)
                        return Fail(actionId, ActionUseFailureKind.UseActionFailed, $"状态表满了，挂不上 {status.StatusId}");
                }
            }
        }

        // ── ② 改状态 ──
        if (spec.Kind is SimulatedActionKind.Item or SimulatedActionKind.Potion)
            StartItemRecast(actionId, spec);
        else
            UseRecastCharge(spec);

        if (spec.AnimationLockMs > 0)
            _animationLockMs = MathF.Max(_animationLockMs, spec.AnimationLockMs);

        var castMs = EffectiveCastMs(spec);
        if (castMs > 0)
        {
            _castingActionId = actionId;
            _castRemainingMs = castMs;
        }

        // 离散事件：动画锁结束是下一次能织入 oGCD 的时刻，读条结束是策略该重新决策的时刻。
        // 复唱事件由 `UseRecastCharge` 自己排（它知道这一发落在哪个组）。
        ScheduleAnimationLockEvent();
        ScheduleCastEvent();

        if (mpCost > 0)
            RestoreMp(-(long)mpCost);
        if (spec.RestoreMpPercent > 0)
            RestoreMp((long)_player.MaxMp * spec.RestoreMpPercent / 100);
        if (castMs == 0 && spec.InstantCastStatus != 0)
            RemoveOwnedStatus(spec.InstantCastStatus);
        if (mpCost == 0 && spec.FreeResourceStatus != 0)
            RemoveOwnedStatus(spec.FreeResourceStatus);
        if (spec.DispelsTargetStatus)
            DispelTargetStatus(statusTarget);

        // ── ③ 施加后果：量谱效果 → 状态 → 累积规则 ──
        //
        // 三条读法各有各的规定，都不能随手调：
        //   1. 量谱效果与状态的条件读的是本动作落下之前那份量谱（`castGauge` 这个快照）。
        //      它们问的是"这一发打出去那一刻，条件成立吗"——Apex Arrow 的 Blast Arrow Ready 条件是
        //      "灵魂之声 ≥ 80"，而它自己会把灵魂之声打掉（`AddSoulVoice(-100)`）。若改成"读过效果之后那份"，
        //      那条条件读到的永远是打完之后的个位数，永远不成立，而这是模拟器里读不出来的那种错
        //      （状态照常挂不上，没有别的东西会红）。
        //   2. 量谱效果先施加、状态后施加，是声明的顺序（技能表里"它改了量谱"列在"它挂了什么"之前）。
        //   3. 累积规则最后跑，条件读的是当前量谱——所以"刚刚改了量谱的那一发"自己也吃得到累积
        //      （唱起歌来的那一发就攒诗心）。累积描述的是当下的世界，不是"这一发的条件"。
        //
        // 容量预检和施加共用动作开始时的量谱与 proc 裁决；中间的复唱和量谱变更不会改变状态挂载表。
        // 资格裁决（`ShouldApplyStatus`）留在 use 时刻做出，连同 WithGaugeStacks 后的状态与目标一起
        // 捕获进待落地项；落地时刻只重放 `ApplyStatus`，不重判资格——否则预检与落地分处两个时刻，
        // "预检放行、落地静默跳过"又会回来。
        //
        // 三段都按下标走而不是 foreach：`IReadOnlyList<T>` 的 foreach 会装箱枚举器
        //（与 `PreconditionsMet` 同一条全局约束）。
        if (spec.GaugeEffects is { } gaugeEffects)
        {
            for (var index = 0; index < gaugeEffects.Count; index++)
            {
                var effect = gaugeEffects[index];
                if (effect.Condition is not { } condition || ConditionMet(condition, castGauge))
                    ApplyGaugeEffect(effect);
            }
        }

        if (appliedStatuses is not null)
        {
            for (var index = 0; index < appliedStatusCount; index++)
            {
                var status = appliedStatuses[index];
                var hostCount = CopyActionStatusHosts(spec, status, statusTarget, statusHosts);
                for (var hostIndex = 0; hostIndex < hostCount; hostIndex++)
                {
                    var statusHost = statusHosts[hostIndex];
                    if (ShouldApplyStatus(status, statusHost, procAllowed[index], castGauge))
                        ScheduleStatusLanding(statusHost, WithGaugeStacks(status, castGauge));
                }
            }
        }

        // 累积规则段：在本动作自身的 `GaugeEffects` 之后逐条判定——条件用的是"本动作效果已经落下"
        // 的那份量谱，于是"唱了那首歌的那个 GCD"本身就能吃到累积。这个顺序是有意的：反过来，第一首歌的
        // 第一个 GCD 不攒，此后每一拍都差一，而那种错从读数上几乎看不出来。
        //
        // 触发类别比的是声明里的那一份（`spec.Kind`），不是调用方传进来的 `actionKind`：
        // "这个动作是 GCD 还是 oGCD"由技能表定义，调用方那一位只管"它是动作还是道具"。
        for (var index = 0; index < _gaugeRuleCount; index++)
        {
            var rule = _gaugeRules[index];
            if (rule.TriggerKind == spec.Kind && ConditionMet(rule.Condition, CurrentGauge))
                ApplyGaugeEffect(rule.Effect);
        }

        // 直伤记账：用当前增伤面板（不是快照）；DoT 才锁面板。威力与段数都按动作落下前的量谱取档。
        // 逐段记账 = 每段各判一次暴击/直击（真机行为），所以纷乱箭那一发是 3 个伤害事件、3 次判定。
        var potency = ResolvePotency(spec, castGauge);
        var hits = ResolveHits(spec, castGauge);
        var damageMultiplier = DamageMultiplierFor(statusTarget);
        var guaranteedHit = spec.GuaranteedCriticalDirectHit
            && (spec.GuaranteedCriticalDirectHitStatus == 0 || OwnsStatus(spec.GuaranteedCriticalDirectHitStatus));
        if (!spec.AoeFromSelf)
            for (var hit = 0; hit < hits; hit++)
                DealDamage(actionId, potency, damageMultiplier, isDot: false, targetObjectId: statusTarget, guaranteedHit: guaranteedHit);
        // AoE：范围内其余敌对实体各吃一份同样的直伤；圆形与扇形共用范围状态的命中判定。
        // 单体动作（半径 0）与圈内没有别的目标时，这一行什么都不做，读数与没有这段代码逐位相同。
        if (spec.AoeRadiusYalms > 0f)
            DealAoeSplash(actionId, potency, hits, statusTarget, spec, guaranteedHit);

        // 消耗放在伤害结算之后：段数与威力取档要看到这一发落下时身上还挂着的那条状态。
        // 先消耗会把"纷乱箭的 3 段"算成 1 段，而那时没有任何东西会红——伤害只是变小了。
        ConsumeStatuses(spec);
        if (spec.ConsumedStatusStack != 0)
            RemoveOwnedStatus(spec.ConsumedStatusStack, singleStack: true);
        if (spec.ReducedRecastActionId != 0 && TryFindSpec(spec.ReducedRecastActionId, out var reduced))
            AdvanceRecastGroup(RecastGroupOf(reduced), spec.RecastReductionMs);

        if (spec.BreaksCombo || (spec.ComboDurationMs > 0 && spec.ComboFromActionId != 0 && !IsComboAfter(spec.ComboFromActionId)))
        {
            _comboActionId = 0;
            _comboExpiresAtMs = 0;
        }
        else if (spec.ComboDurationMs > 0)
        {
            _comboActionId = actionId;
            _comboExpiresAtMs = _clock.ElapsedMs + spec.ComboDurationMs;
        }

        if (_simulationHooks is { } hooks)
        {
            _hookActionTargetObjectId = statusTarget;
            try
            {
                hooks.ApplyAfterAction(actionId, HookWorldView, HookWorldMutator);
            }
            finally
            {
                _hookActionTargetObjectId = 0;
            }
        }

        RecordActionUsed(actionId, spec);
        // 武器技能序号只在成功路径上推进，与 `RecordActionUsed` 同一时刻——失败不消耗序号，
        // 于是"第 k 发武器技能"永远指真的打出去的那一发。
        if (spec.Kind == SimulatedActionKind.Gcd)
            _weaponUseCount++;
        ActionRequests++;
        // 成功提交的 GCD 数（只这一条成功路径会走到这里；oGCD 与道具不算）。
        if (spec.Kind == SimulatedActionKind.Gcd && InRecoveryWindow(_clock.ElapsedMs))
            PostResurrectionGcds++;
        LastActionId = actionId;
        LastSuccessfulActionId = actionId;
        LastFailureActionId = 0;
        LastFailureReason = null;
        return ActionUseResult.Success;
    }
}

