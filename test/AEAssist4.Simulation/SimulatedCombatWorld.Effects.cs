using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
// Contracts 里也有一个同名枚举，这里要的是 MemApi 的那个（与 BardScenarioController 的别名口径一致）。
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.Simulation;

// 条件判定与效果施加：`SimulatedCombatWorld` 的这一部分。
public sealed partial class SimulatedCombatWorld
{
    // ── 可用性前提 ───────────────────────────────────────────────────
    //
    // 判定只有这一处实现。`IsReady` 与 `TryUseAction` 共用它——两处各判一遍就是两个可能不同的答案，
    // 正是本仓库反复在防的那一类。

    /// <summary>一条前提是否满足。判据只认世界自己持有的事实（量谱、状态表、玩家等级），不掷骰子。</summary>
    /// <remarks>
    /// 量谱那几条是职业无关的：它们只说"某个字段不低于／等于／不等于某个值"，字段怎么读由那个职业的
    /// `JobGaugeModel` 回答。所以这个函数里没有"诗人"——`SongActive` 就是"活动歌字段 ≠ 0"，
    /// 由 `SimulatedSkillCondition.SongActive()` 声明出来，不是这里的一段分支。
    ///
    /// 读不到就判不满足：没有模型（未注册的职业、空量谱）或字段不属于当前职业时，条件一律不成立。
    /// 这与 ACR 侧"空量谱一律当作条件不成立"同口径（`frame.JobGauge?.Bard is { } gauge` 那种先判非空），
    /// 不能抛、也不能靠"默认值恰好等于 0"碰巧判对。
    ///
    /// 收 `gauge` 而不是自己读当前量谱：量谱那一项的条件要能对着一个指定的载荷快照判
    ///（`TryUseAction` 里状态条件读的是"本动作效果落下之前"那份），于是"读哪一刻"由调用方明说。
    /// 三条调用路径各自传什么写在调用点。
    /// </remarks>
    private bool ConditionMet(in SimulatedSkillCondition condition, in JobGaugePayload gauge) =>
        condition.Kind switch
        {
            SimulatedConditionKind.OwnsStatus => OwnsStatus(condition.StatusId),
            SimulatedConditionKind.LacksStatus => !OwnsStatus(condition.StatusId),
            SimulatedConditionKind.OwnsStatusOrGaugeAtLeast => OwnsStatus(condition.StatusId)
                || SimulatedGaugeRegistry.TryReadField(gauge, condition.Field.Id, out var resource) && resource >= condition.Value,
            // 二选一：两条里任意一条在身即可（"鹰眼或纷乱箭"）。两条都按 `OwnsStatus` 的同一份判据
            //（施加者必须是自己），不是另写一种"身上有"。
            SimulatedConditionKind.OwnsAnyStatus =>
                OwnsStatus(condition.StatusId) || OwnsStatus((uint)condition.Value),
            // 层数门（返场余音按尾声种类数取威力）：判据是"自己身上、施加者是自己"的同一份读数。
            SimulatedConditionKind.OwnsStatusWithStacks =>
                OwnedStatusStacks(condition.StatusId) >= condition.Value,
            // 阈值 `Value` 是 int，字段读数也是 int（模型负责把 byte/long 安全地送过来）——
            // 比较不经过任何窄化，所以不会出现"超出 int 范围的读数被读成负数"那种判反。
            SimulatedConditionKind.GaugeAtLeast =>
                SimulatedGaugeRegistry.TryReadField(gauge, condition.Field.Id, out var atLeast) && atLeast >= condition.Value,
            SimulatedConditionKind.GaugeEquals =>
                SimulatedGaugeRegistry.TryReadField(gauge, condition.Field.Id, out var equal) && equal == condition.Value,
            SimulatedConditionKind.GaugeNotEquals =>
                SimulatedGaugeRegistry.TryReadField(gauge, condition.Field.Id, out var notEqual) && notEqual != condition.Value,
            _ => false,
        };

    /// <summary>
    /// 规格声明的全部前提是否满足；不满足时通过 <paramref name="unmet"/> 给出是哪一条——
    /// 只说"前提不满足"而不说是哪条，推演跑红时看不出该改什么。
    /// </summary>
    private bool PreconditionsMet(in SimulatedActionSpec spec, out SimulatedSkillCondition unmet)
    {
        // null = 这条规格没有前提（绝大多数动作如此），直接算满足。
        if (spec.Preconditions is not { } conditions)
        {
            unmet = default;
            return true;
        }

        // 按下标走，不用 foreach：`Preconditions` 的静态类型是 `IReadOnlyList<T>`，对它 foreach 会走
        // 接口的 `GetEnumerator()`——数组那个枚举器是结构体，经接口返回就得装箱，于是每帧一发、每发几十字节。
        // `IsReady` 在读帧路径上（`ReadActionEntry` 调它），而"回填零分配"是这个世界的硬口径之一，
        // `SteadyStatePublishingDoesNotAllocate` 会当场抓住（声明了前提的动作上，实测每帧 40 字节）。
        for (var index = 0; index < conditions.Count; index++)
        {
            var condition = conditions[index];
            if (ConditionMet(condition, CurrentGauge))
                continue;
            unmet = condition;
            return false;
        }

        unmet = default;
        return true;
    }

    /// <summary>
    /// "自己身上有某个状态"，判据与 `FrameQuery.HasOwnedStatus` 同一口径：挂载目标是自己、施加者也是自己。
    /// 施加者那一半不能省——同一个（目标, 状态）允许有多条（施加者不同），别人挂的那条不算"自己有"；
    /// 施加者读不到（null）同样不算。
    /// </summary>
    private bool OwnsStatus(uint statusId)
    {
        // 按（目标, 状态）找到那一条之后还要查施加者：同一条允许有多条（施加者不同）。
        var index = IndexOfStatus(_statuses, _statusCount, _player.ObjectId, statusId);
        return index >= 0 && _statuses[index].SourceObjectId == _player.ObjectId;
    }

    // 自己身上那条状态的层数；不在身（或施加者不是自己）报 0。
    private int OwnedStatusStacks(uint statusId)
    {
        var index = IndexOfStatus(_statuses, _statusCount, _player.ObjectId, statusId);
        return index >= 0 && _statuses[index].SourceObjectId == _player.ObjectId
            ? _statuses[index].Stacks ?? 1
            : 0;
    }

    /// <summary>把一条不满足的前提渲染成一句可读中文：带载荷（字段名、状态 id、阈值），不只打一个数字。</summary>
    /// <remarks>
    /// 这条是设计里的可读性要求：失败原因只报笼统的"不就绪"时，"前提挡的"与"复唱没走完"长得一样，
    /// 而这两件事的处置完全不同。字段名取 `SimulatedGaugeField.Name`（"活动歌""灵魂之声"…），
    /// 不在这里强转任何职业枚举——所以加职业时这个函数一个字都不用改。
    /// </remarks>
    private static string Describe(in SimulatedSkillCondition condition) => condition.Kind switch
    {
        SimulatedConditionKind.OwnsStatus => $"身上有状态 {condition.StatusId}",
        SimulatedConditionKind.OwnsStatusWithStacks => $"身上状态 {condition.StatusId} 至少 {condition.Value} 层",
        // `Value` 里存的是第二条状态 id（见 `OwnsAnyStatus` 的注释）。
        SimulatedConditionKind.OwnsAnyStatus => $"身上有状态 {condition.StatusId} 或 {(uint)condition.Value}",
        SimulatedConditionKind.LacksStatus => $"身上没有状态 {condition.StatusId}",
        SimulatedConditionKind.OwnsStatusOrGaugeAtLeast => $"身上有状态 {condition.StatusId} 或量谱 {condition.Field.Name} 不低于 {condition.Value}",
        SimulatedConditionKind.GaugeAtLeast => $"量谱 {condition.Field.Name} 不低于 {condition.Value}",
        // 活动歌那个字段的取值域就是 `BardSong`，报枚举名比报数字可读（"活动歌是 WanderersMinuet"
        // 比"活动歌等于 3"更像一句话）。这不是世界认识诗人：取值域由字段的身份决定，
        // 别的职业的字段照这个形状给它自己的取值域加一条格式化即可。
        SimulatedConditionKind.GaugeEquals when condition.Field.Id == SimulatedGaugeFieldId.ActiveSong =>
            $"活动歌是 {(BardSong)condition.Value}",
        SimulatedConditionKind.GaugeEquals => $"量谱 {condition.Field.Name} 等于 {condition.Value}",
        SimulatedConditionKind.GaugeNotEquals => $"量谱 {condition.Field.Name} 不等于 {condition.Value}",
        _ => condition.Kind.ToString(),
    };


    // ── 咏唱与状态 ──────────────────────────────────────────────────

    private void AdvanceCast(long deltaMs)
    {
        if (_castRemainingMs <= 0)
            return;
        _castRemainingMs = Math.Max(0, _castRemainingMs - deltaMs);
        if (_castRemainingMs == 0)
            _castingActionId = 0;
    }

    // 状态表的键是（挂载目标, 状态 id）——同一个状态挂在两个人身上是两条。
    private static int IndexOfStatus(ReadOnlySpan<StatusSnapshot> table, int count, ulong targetObjectId, uint statusId) =>
        IndexOfKey(table, count, (targetObjectId, statusId), StatusKeyOf);

    private static readonly Func<StatusSnapshot, (ulong TargetObjectId, uint StatusId)> StatusKeyOf =
        static status => (status.TargetObjectId, status.StatusId);

    private bool CanApplyStatus(ulong targetObjectId, in SimulatedAppliedStatus status)
    {
        // 已经挂着就刷新，不新增一条——真实游戏里同一个状态再次命中就是这个行为。
        if (IndexOfStatus(_statuses, _statusCount, targetObjectId, status.StatusId) >= 0)
            return true;
        return _statusCount < _statuses.Length;
    }

    // 这一条状态此刻到底该不该施加。判据只有这一处，容量预检与施加循环都调它——
    // 两处各写一份的话，"预检放行、施加静默跳过"就会重新出现。
    //   ① proc 裁决（已在进入两个循环之前算好一次，见 `ProcAllows` 与 `Action.cs` 的位图）；
    //   ② 声明条件（灵魂之声 ≥ 80 之类）；
    //   ③ `RefreshOnly`：该状态已经挂着才施加/刷新（Iron Jaws 只续已有的 DoT）。
    //
    // ③ 有一处结算延迟的例外（`RefreshOnlyGraceMs`）：日志里 DoT 的起边比产生它的 cast 晚
    // 1 241–1 332 ms（服务器结算），而世界从施加那一刻起算 45 秒，于是世界总比日志早到期。
    // 世界的 DoT 刚到期、日志那边还挂着的这一小段里，真机打出去的那发 Iron Jaws 其实命中了
    // 一条活着的 DoT；判成"没有"会让整场此后都铺不出 DoT（`Iron Jaws` 是唯一的续法）。
    // 只放宽"刚刚到期"这一种情形：这一格只在 `AdvanceStatuses` 移除时写，
    // 所以"从来没挂过"的状态仍然判 false，`negative-results.md` 的那条不会回来。
    private bool ShouldApplyStatus(in SimulatedAppliedStatus status, ulong statusHost, bool procAllowed,
        in JobGaugePayload castGauge)
    {
        if (!procAllowed)
            return false;
        if (status.Condition is { } condition && !ConditionMet(condition, castGauge))
            return false;
        if (!status.RefreshOnly)
            return true;
        if (IndexOfStatus(_statuses, _statusCount, statusHost, status.StatusId) >= 0)
            return true;
        return ExpiredWithinGrace(status.StatusId, statusHost);
    }

    // 记下一条"刚刚到期"的状态。同一趟 `AdvanceStatuses` 里 1200 与 1201 会先后到期，
    // 所以这里按 (目标, 状态) 去重追加，而不是覆盖一格。
    private void RecordExpiredStatus(uint statusId, ulong targetObjectId, long atMs)
    {
        for (var index = 0; index < _expiredSlotCount; index++)
        {
            if (_expiredStatusIds[index] != statusId || _expiredTargetObjectIds[index] != targetObjectId)
                continue;
            _expiredAtMsBySlot[index] = atMs;
            return;
        }

        // 满了就丢最旧的一格：宽限只有 1.9 秒，塞满 512 格说明整张表都在同一刻到期，
        // 那种情形下多留一格也救不回什么，而数组不能越界（`ApplyStatus` 里的静默丢弃同理）。
        if (_expiredSlotCount >= _expiredStatusIds.Length)
        {
            var oldest = 0;
            for (var index = 1; index < _expiredSlotCount; index++)
            {
                if (_expiredAtMsBySlot[index] < _expiredAtMsBySlot[oldest])
                    oldest = index;
            }

            _expiredSlotCount--;
            _expiredStatusIds[oldest] = _expiredStatusIds[_expiredSlotCount];
            _expiredTargetObjectIds[oldest] = _expiredTargetObjectIds[_expiredSlotCount];
            _expiredAtMsBySlot[oldest] = _expiredAtMsBySlot[_expiredSlotCount];
        }

        _expiredStatusIds[_expiredSlotCount] = statusId;
        _expiredTargetObjectIds[_expiredSlotCount] = targetObjectId;
        _expiredAtMsBySlot[_expiredSlotCount] = atMs;
        _expiredSlotCount++;
    }

    private bool ExpiredWithinGrace(uint statusId, ulong targetObjectId)
    {
        for (var index = 0; index < _expiredSlotCount; index++)
        {
            if (_expiredStatusIds[index] != statusId || _expiredTargetObjectIds[index] != targetObjectId)
                continue;
            return _clock.ElapsedMs - _expiredAtMsBySlot[index] <= RefreshOnlyGraceMs;
        }

        return false;
    }

    private void ApplyStatus(ulong targetObjectId, in SimulatedAppliedStatus status)
    {
        // 每次施加/刷新都换新实例号：旧实例上的 DoT/到期事件按号查不到，自然失效。
        var instanceId = ++_nextStatusInstance;
        var expiresAtMs = _clock.ElapsedMs + status.DurationMs;
        var index = IndexOfStatus(_statuses, _statusCount, targetObjectId, status.StatusId);
        if (index >= 0)
        {
            _statuses[index] = _statuses[index] with
            {
                SourceObjectId = _player.ObjectId,
                RemainingMs = status.DurationMs,
                Stacks = status.Stacks,
                CanDispel = status.CanDispel
            };
            // 刷新 = 重拍快照（旧面板作废），跳伤害计时也从头起算。
            _statusRuntimes[index] = RuntimeFor(status, targetObjectId, expiresAtMs, instanceId);
            RecordStatusChange(DiagnosticStatusChange.Refreshed, status.StatusId, targetObjectId, status.DurationMs);
            ScheduleStatusEvents(index);
            return;
        }

        // 走到这里说明 `CanApplyStatus` 的容量预检放行了。但预检不是聚合判据：它逐条问"现在放得下
        // 吗"，不会把本次提交里已经被它放行的条目从空位里扣掉。所以"一次挂两条新状态、而表里只剩一格"
        // 时，第二条会走到这里。这里是静默丢（与引入条件化状态之前的既有行为逐字一致）。
        //
        // 不改成抛：那会让异常穿出 `TryUseAction`，而调用方（宿主 / ACR）没有任何地方预期 `TryUseAction`
        // 抛异常——它只预期"成功 / 带原因的失败"。也不在这一层兜"整次失败"：那算另一条 lane
        //（`CanApplyStatus`）的语义。要让预检成为聚合判据，改动点在 `Action.cs` 的预检循环里
        //（先把本次会新增的不同键条数数出来，超了就走已有的 `Fail(..., "状态表满了，挂不上 {id}")`），
        // 不在这一层。这条是已知缺口，本文不改它。
        if (_statusCount >= _statuses.Length)
            return;
        _statusRuntimes[_statusCount] = RuntimeFor(status, targetObjectId, expiresAtMs, instanceId);
        _statuses[_statusCount++] = new StatusSnapshot(targetObjectId, status.StatusId, _player.ObjectId,
            status.DurationMs, status.Stacks) { CanDispel = status.CanDispel };
        RecordStatusChange(DiagnosticStatusChange.Applied, status.StatusId, targetObjectId, status.DurationMs);
        ScheduleStatusEvents(_statusCount - 1);
    }

    // 层数可以从"动作落下之前"的量谱取（光明神的最终乐章：尾声种类数 → 2964/3863 的层数）。
    // 读法与条件共用同一个字段读取；字段读不到时按 1 层（状态本身仍然挂上，只是没有层数加成）。
    private static SimulatedAppliedStatus WithGaugeStacks(in SimulatedAppliedStatus status, in JobGaugePayload gauge)
    {
        if (status.StacksFromGauge.Id == SimulatedGaugeFieldId.None)
            return status;
        var stacks = SimulatedGaugeRegistry.TryReadField(gauge, status.StacksFromGauge.Id, out var value)
            ? Math.Clamp(value, 1, byte.MaxValue)
            : 1;
        return status with { Stacks = (byte)stacks };
    }

    // 施加那一刻的两份快照：增伤面板 + 暴击/直击的发动率与倍率。两者都一直用到下次刷新。
    //
    // 发动率这一份在真机上同样锁：战斗之声（+20% 直击）挂着时挂上去的 DoT，buff 到期之后
    // 每跳仍然按 20% 直击结算。所以 DoT 的期望值不能读"当下的率"，只能读这一份。
    private StatusRuntime RuntimeFor(in SimulatedAppliedStatus status, ulong targetObjectId,
        long expiresAtMs, uint instanceId)
    {
        if (status.Potency <= 0f)
            return StatusRuntime.None with { ExpiresAtMs = expiresAtMs, InstanceId = instanceId };
        var rates = CurrentHitRates();
        return new StatusRuntime(DamageMultiplierFor(targetObjectId), status.Potency, status.TickIntervalMs, 0,
            rates.CriticalHitRate, rates.CriticalHitMultiplier, rates.DirectHitRate, rates.DirectHitMultiplier)
        {
            ExpiresAtMs = expiresAtMs,
            InstanceId = instanceId
        };
    }

    // proc 的裁决。两条来源互斥，不是一个叠一个：
    //   * 声明了脚本（对应接缝非空）→ 只按脚本判。鹰眼的契约是"第几次武器技能提交之后给"，
    //     所以查的是 `weaponUseOrdinal`，不是 `useOrdinal`——后者数的是"这个动作自己的提交次数"
    //     （`_usedActionCounts`，见 `Action.cs:195`），与"武器技能序号"不是一回事：同一个全局序号下，
    //     打的是 Burst Shot 还是 Ladonsbite 会让 `useOrdinal` 分别是 1 和 2。
    //   * 没声明脚本（或该接缝的集合为空）→ 按 `ProcPermille` 做概率采样（不用
    //     `EveryNthUse` 的确定性节拍）。真机口径是百分比：鹰眼 35%（重射/速射 20%）。
    private bool ProcAllows(uint actionId, in SimulatedAppliedStatus status, int useOrdinal, int weaponUseOrdinal)
    {
        if (status.Proc == SimulatedProcKind.HawksEye && _procScript is { } hawksScript)
        {
            // 观测到的 grant 流是最高优先级：日志里那一条 `applybuff` 有 packet 级因果证据，
            // 它说"这一发给了"就是给了、说"没给"就是没给。这一档不与序号通道取并集、
            // 也不回落到概率采样——否则"哪个更容易给就给"会把覆盖率当成绩，实测白送 650 次
            // 假 grant、漏 50 次真的。
            if (hawksScript.HawksEyeEvidence == SimulatedProcEvidence.GrantObserved)
            {
                return hawksScript.HawksEyeAfterActionUse.Count > 0
                    && hawksScript.HawksEyeAfterActionUse.TryGetValue(actionId, out var observed)
                    && observed.Contains(useOrdinal);
            }

            // 逐发通道优先：键是 `(动作 id, 这个动作自己的第几次提交)`。它不受"重放漏了一发别的 GCD"
            // 影响，而全局武器技能序号会——逐发通道因此取代了按全局序号匹配。
            //
            // 两处都用而不是"有逐发就不看序号"：逐发通道只覆盖有日志证据的那几发（实测 946 段
            // 对应 946 发），而序号那条覆盖的是"这一发之后世界该有鹰眼"的整段可达范围。回看窗口
            // （`HawksEyeLookbackGcds`）在序号那条上的作用就是给世界多个可挂点，不是多给运气。
            // 这一档是 `CastOnlyInference`：两路都只是推断、没有观测证据，才允许取并集。
            if (hawksScript.HawksEyeAfterActionUse.Count > 0
                && hawksScript.HawksEyeAfterActionUse.TryGetValue(actionId, out var ordinals)
                && ordinals.Contains(useOrdinal))
            {
                return true;
            }

            if (hawksScript.HawksEyeAfterWeaponUse.Count > 0)
            {
                // 非武器技能（`weaponUseOrdinal == 0`）不可能是"武器技能之后"：脚本只说武器技能序号。
                if (weaponUseOrdinal > 0 && hawksScript.HawksEyeAfterWeaponUse.Contains(weaponUseOrdinal))
                    return true;
            }

            // 声明了任一通道就是显式声明"其余各发不发"：不再回落到概率采样，否则那条随机源
            // 会在同一次提交里与脚本争谁说了算，而两种判据的失败症状完全不同（一个多发、一个少发）。
            if (hawksScript.HawksEyeAfterActionUse.Count > 0 || hawksScript.HawksEyeAfterWeaponUse.Count > 0)
                return false;
        }

        if (status.ProcPermille <= 0)
            return true;

        // 采样键 = (seed, 接缝, 绝对时刻, 这个动作自己的提交序号)。
        // - 绝对时刻而不是"第几次判定"：改切片粒度不该改运气（错配陷阱）。
        // - 这个动作自己的 `useOrdinal` 而不是全局序号：真机上每个技能各有一条独立判定，
        //   混用全局序号会让"多打一发别的技能"改变这一发的运气。
        return SimulatedProcSampler.Judge(
            ProcSeed,
            SimulatedProcSource.HawksEye,
            _clock.ElapsedMs,
            useOrdinal,
            status.ProcPermille,
            SimulatedProcSampler.Permille);
    }

    // 消耗自己身上的状态（辉煌箭吃鹰眼与纷乱箭）。判据与 `OwnsStatus` 同一条：目标是自己、施加者也是自己；
    // 别人挂的同 id 状态不算"自己的 proc"，不能替它吃掉。
    //
    // `ConsumeOnlyFirstAvailableStatus` = 按 `ConsumedStatuses` 的顺序只吃第一个还挂着的，
    // 其余保留。辉煌箭/影噬箭靠它实现真机语义：纷乱箭优先、没有纷乱箭才吃鹰眼，不能一次双吃——
    // 两者同存时第二发仍可用鹰眼（FFLogs 的移除事件与官方纷乱箭说明一致）。
    private void ConsumeStatuses(in SimulatedActionSpec spec)
    {
        if (spec.ConsumedStatuses is not { } consumed)
            return;
        for (var index = 0; index < consumed.Count; index++)
        {
            if (spec.ConsumeOnlyFirstAvailableStatus
                && IndexOfOwnedStatus(consumed[index]) < 0)
            {
                continue;
            }

            RemoveOwnedStatus(consumed[index]);
            if (spec.ConsumeOnlyFirstAvailableStatus)
                return;
        }
    }

    // 自己身上这条状态的下标；没有则 -1。判据与 `RemoveOwnedStatus` / `OwnsStatus` 一致。
    private int IndexOfOwnedStatus(uint statusId)
    {
        var index = IndexOfStatus(_statuses, _statusCount, _player.ObjectId, statusId);
        return index >= 0 && _statuses[index].SourceObjectId == _player.ObjectId ? index : -1;
    }

    // 两张表同下标、同生命周期，所以删一条必须一起搬。只搬 `_statuses` 会让后面每一条的 DoT 快照
    // 都错位到上一条身上（症状是"刷新了毒，跳出来的却是风"），而且没有任何东西会当场红。
    private void RemoveOwnedStatus(uint statusId)
    {
        var index = IndexOfStatus(_statuses, _statusCount, _player.ObjectId, statusId);
        if (index < 0 || _statuses[index].SourceObjectId != _player.ObjectId)
            return;
        RecordStatusChange(DiagnosticStatusChange.Removed, _statuses[index].StatusId,
            _statuses[index].TargetObjectId, remainingMs: null);
        for (var move = index; move + 1 < _statusCount; move++)
        {
            _statuses[move] = _statuses[move + 1];
            _statusRuntimes[move] = _statusRuntimes[move + 1];
        }
        _statusCount--;
    }

    // 死亡清空玩家身上的全部状态（爆发 buff / 歌 / proc 都在这里），目标身上的 DoT 留着：
    // 真实游戏里死的是玩家，挂在 Boss 身上的毒不会因为玩家躺下而消失。复唱表也不动——
    // 这条是需求里明写的"死亡清 buff 不清 CD"。
    //
    // 删除必须两张表一起搬（与 `RemoveOwnedStatus` 同一条理由）：只搬 `_statuses` 会让后面
    // 每一条的 DoT 快照错位到上一条身上，而没有任何东西会当场红。
    private void ClearPlayerStatuses()
    {
        var playerId = _player.ObjectId;
        var kept = 0;
        for (var index = 0; index < _statusCount; index++)
        {
            if (_statuses[index].TargetObjectId == playerId)
            {
                // 死亡清 buff：每一条都在此刻被移除（诊断时间轴只记录，不改下面这条搬运）。
                RecordStatusChange(DiagnosticStatusChange.Removed, _statuses[index].StatusId,
                    _statuses[index].TargetObjectId, remainingMs: null);
                continue;
            }
            if (kept != index)
            {
                _statuses[kept] = _statuses[index];
                _statusRuntimes[kept] = _statusRuntimes[index];
            }

            kept++;
        }

        _statusCount = kept;
    }
}

