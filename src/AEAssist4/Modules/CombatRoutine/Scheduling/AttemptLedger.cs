using AEAssist4.CombatRoutine.Contracts;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine;

// attempt 状态迁移回调：ledger 更新完 attempt 状态后调用（index 指向刚更新的 attempt）。
// 宿主编排层在此挂优先级请求绑定结算、警告日志、执行历史与事件投递。
internal delegate void AttemptTransitioned(int index, ActionAttemptState state, ContractErrorCode evidence);

// attempt ledger：进行中/已结束 attempt 的有界列表、事件关联（确定性 FIFO 匹配 + 批内去重）、超时结算与执行历史。
// 只做记账；迁移副作用（请求历史/投递/警告）由 onTransitioned 回调的编排层负责。
internal sealed class AttemptLedger
{
    private readonly List<ActionAttempt> _attempts = [];
    private readonly HashSet<(ushort Source, ulong Sequence)> _consumedEvents = [];
    private readonly BoundedHistory<ExecutionHistoryEntry> _history;
    private readonly Action<string> _log;
    private readonly int _historyCapacity;
    private long _attemptSequence;
    private long _submitted;
    private long _historySequence;
    // 截断窗口（ExecutionHistory.CutoffMs）：被挤出容量那条最旧记录的时刻；0 表示还没有裁剪过。
    // 只在 `Record` 里、且只在容量已满时推进。**实际上**它停在 0 只会因为"条目还没满过"；
    // 构造上还有第二种可能——被挤掉的每一条时刻都恰好是 0——但那条路径要靠"为真实结算写下 0 时刻"
    // 才成立，而那个成因已经不存在了（见 `Record` 的注释）。
    private long _historyCutoffMs;

    public AttemptLedger(int attemptCapacity, int historyCapacity, Action<string> log)
    {
        Capacity = attemptCapacity;
        _historyCapacity = historyCapacity;
        _history = new(historyCapacity);
        _log = log;
    }

    public int Capacity { get; }
    public IReadOnlyList<ActionAttempt> Attempts => _attempts;

    // 累计提交过的 attempt 数（单调递增，**不随容量淘汰回退**）。
    //
    // 为什么不能拿 `Attempts.Count` 当这个数：那是个容量 64 的滚动列表，满了就 `RemoveAt(0)`，
    // 于是它只会涨到 64 然后永远停在那里——一场打够 64 个动作的仗之后，任何"这一区间提交了几发"
    // 的读数都会恒为 0，而那正是最需要它有效的时候。
    public long SubmittedCount => _submitted;

    // 尝试序号（epoch 内单调递增，与 AttemptId.Sequence 配套）。
    public long NextSequence() => ++_attemptSequence;

    // 执行历史快照（有界 + 截断时刻；截断表达"查不到 ≠ 没发生"）。
    public ExecutionHistory Snapshot() => new(_history.Snapshot(), _historyCutoffMs);

    public void Add(ActionAttempt attempt)
    {
        _submitted++;
        if (_attempts.Count == Capacity)
            _attempts.RemoveAt(0);
        _attempts.Add(attempt);
    }

    // 消费事件批：仅 epoch、提交边界、actor、实际身份兼容且双方 target 相同的 Submitted attempt 被确认/拒绝；
    // 一个事件最多完成一个 attempt，重复 batch event 不产生第二次迁移；未匹配事件记录 External。
    public void Correlate(CombatEventBatch batch, long epoch, AttemptTransitioned onTransitioned)
    {
        foreach (var item in batch.Events.Span)
        {
            if (!_consumedEvents.Add((item.SourceOrdinal, item.SourceSequence)))
                continue;

            var index = FindMatchingAttempt(item, batch.Events.Span, epoch);
            if (index < 0)
            {
                _log($"External:{item.ActionId}");
                continue;
            }

            // 事件带错误码（ErrorCode != None）视为拒绝证据，否则视为战果确认。
            //
            // **这里就是"生效"与"确认"的分界点**（P2-WP5 的
            // `ActionEffectAndCastStartedAreDifferentEdges`）。动作事件到达意味着
            // **效果已经发生**——那是三时刻里的第二段（生效），而"本地观测到确认"是第三段。
            // 以前两者折成一档，于是 `ExecutionHistoryEntry` 的生效时刻永远缺值，
            // 规划侧只能猜。
            var rejected = item.ErrorCode != ContractErrorCode.None;
            var effectiveAtMs = rejected
                ? ExecutionHistoryEntry.UnknownEffectiveAtMs
                : batch.WindowEndMs;
            Transition(
                index,
                rejected ? ActionAttemptState.Rejected : ActionAttemptState.Confirmed,
                rejected ? item.ErrorCode : ContractErrorCode.None,
                effectiveAtMs,
                onTransitioned);
        }
    }

    // 道具/药水的确认通道：物品不进动作事件批，"喝下去了"的唯一证据是道具自己的复唱起转。
    // 提交前刚确认过它不在复唱，所以看到复唱在转就是这一口的确认，不必等服务器。
    public void ConfirmItems(CombatFrame frame, AttemptTransitioned onTransitioned)
    {
        for (var index = 0; index < _attempts.Count; index++)
        {
            var attempt = _attempts[index];
            if (attempt.State != ActionAttemptState.Submitted || attempt.ActionKind is not (ActionKind.Item or ActionKind.Potion))
                continue;
            if (FrameQuery.Action(frame, attempt.ActionKey) is { CooldownRemainingMs: > 0 })
                Transition(index, ActionAttemptState.Confirmed, ContractErrorCode.None, ExecutionHistoryEntry.UnknownEffectiveAtMs, onTransitioned);
        }
    }

    // 超时结算：deadline 已过仍 Submitted 的 attempt 恰好一次进入 TimedOut。
    public void Expire(long nowMs, AttemptTransitioned onTransitioned)
    {
        for (var index = 0; index < _attempts.Count; index++)
            if (_attempts[index].State == ActionAttemptState.Submitted && _attempts[index].DeadlineMs <= nowMs)
                Transition(index, ActionAttemptState.TimedOut, ContractErrorCode.None, ExecutionHistoryEntry.UnknownEffectiveAtMs, onTransitioned);
    }

    // 取消全部进行中的 attempt（stop/reload/scope 变更）。
    public void CancelSubmitted(AttemptTransitioned onTransitioned)
    {
        for (var index = 0; index < _attempts.Count; index++)
            if (_attempts[index].State == ActionAttemptState.Submitted)
                Transition(index, ActionAttemptState.Cancelled, ContractErrorCode.None, ExecutionHistoryEntry.UnknownEffectiveAtMs, onTransitioned);
    }

    // fire-and-forget：提交成功当帧直接确认（不等待服务器回包；作者显式声明确认策略）。
    public void ConfirmNow(AttemptId id, AttemptTransitioned onTransitioned)
    {
        for (var index = 0; index < _attempts.Count; index++)
            if (_attempts[index].Id == id && _attempts[index].State == ActionAttemptState.Submitted)
            {
                Transition(index, ActionAttemptState.Confirmed, ContractErrorCode.None, ExecutionHistoryEntry.UnknownEffectiveAtMs, onTransitioned);
                return;
            }
    }

    // 窗口输入统计：确认的 weave 按 epoch + GCD 周期过滤（Confirmed 已结束、列表只按容量淘汰，不按周期过滤会跨周期累积）；
    // Submitted 预留同样按 GCD 周期过滤。
    //
    // **为什么预留也要按周期过滤**（2026-10-17 真机故障）：不按周期过滤时，一发"游戏那边认不出、
    // 于是永远等不到事件"的 attempt 会把 GCD lane / oGCD lane 一直关到 3000ms 超时（`ActionAttemptWindowMs`），
    // 真机日志里就是 GCD 间隔 3.00s / 3.68s、以及充能满了的 oGCD 出不去。
    // **周期翻页本身就是"上一发确实打出去了"的证据**：`GcdCycle` 由 GCD 复唱重新起转推出来，
    // 上一发没执行就不会翻页。所以它对同一圈仍然有约束力（同一个 GCD 周期不许发第二个 GCD），
    // 对新一圈则不该再有——契约里这两个字段的名字本来就写着"本 GCD 周期"（`ExecutionWindow`）。
    //
    // **GCD 预留还有第二个释放判据**（2026-10-18 修）：上面那条"周期翻页"要求复唱真的重新起转，
    // 也就是要求这一发真的执行了——于是"游戏接单但没执行"那一格**释放条件绕回了失败本身**，
    // 唯一出口是 3000ms 超时，而 GCD 复唱不重启，周期也永远不会翻页。真机形态就是 3.00s / 3.68s 的 GCD 间隔。
    // 所以另外认一条证据：复唱已经转好（剩余归零）并停住超过 `GcdQueueMissGraceMs`。
    // 排队中的 GCD 在复唱归零那一刻执行，一帧就能看到复唱重新起转，停住 200ms 就说明这一发不会再来。
    // 旧框架（AEAssist）在同一格里的节奏是 100ms × 600ms：被驳回立刻返回，让上层下一拍重来。
    public (int ConfirmedWeaves, bool GcdReserved, int OgcdReserved) Summarize(long epoch, long gcdCycle, long nowMs, bool gcdReady)
    {
        ObserveGcdReady(nowMs, gcdReady);
        var confirmedWeaves = 0;
        var gcdReserved = false;
        var ogcdReserved = 0;
        for (var index = 0; index < _attempts.Count; index++)
        {
            var attempt = _attempts[index];
            if (attempt.Id.Epoch == epoch && attempt.Lane != ActionLane.Gcd && attempt.State == ActionAttemptState.Confirmed && attempt.GcdCycle == gcdCycle)
                confirmedWeaves++;
            if (attempt.State != ActionAttemptState.Submitted)
                continue;
            if (attempt.GcdCycle != gcdCycle)
                continue;
            if (attempt.ActualId != 0 && attempt.Lane == ActionLane.Gcd)
                gcdReserved |= !GcdQueueProvablyMissed(attempt, nowMs);
            else if (attempt.Lane != ActionLane.Gcd)
                ogcdReserved++;
        }
        return (confirmedWeaves, gcdReserved, ogcdReserved);
    }

    // GCD 预留的第二个释放判据的宽限（复唱归零之后的余量）。
    // 200ms 是"执行会让复唱立刻重新起转"那个观测间隔的十几倍，同时远小于 `ActionAttemptWindowMs`，
    // 所以它把三秒空洞压掉，又不会在真正执行的那一帧提前放手。
    private const long GcdQueueMissGraceMs = 200;

    // 复唱"转好"这一段的起点（帧时间轴毫秒）；不在转好段里时为 null。
    private long? _gcdReadySinceMs;

    // 上一次观测过转好事实的帧时刻。同一帧可能算两次窗口（`ExecuteFrame` 里一次、`Submit` 提交前重算一次），
    // 按帧时刻去重，否则"停住多久"会按调用次数而不是按帧推进。取 `long.MinValue` 而不是 0：
    // 第一帧的时刻就是 0 是合法取值（帧时间轴以插件启动为原点），拿 0 当"没观测过"会漏掉那一帧。
    private long _gcdReadyObservedAtMs = long.MinValue;

    // 复唱转好区间的起点随观测推进；不转好时清空，好让下一次转好重新起算。
    private void ObserveGcdReady(long nowMs, bool gcdReady)
    {
        if (_gcdReadyObservedAtMs == nowMs)
            return;

        _gcdReadyObservedAtMs = nowMs;
        if (!gcdReady)
        {
            _gcdReadySinceMs = null;
            return;
        }

        _gcdReadySinceMs ??= nowMs;
    }

    // 这一发 GCD 的排队窗口是不是已经确定错过了：复唱转好，并且"转好"或"提交"里**较晚**的那一个已经过去宽限。
    // 取较晚的那个是必需的：提交时复唱就已经转好的那种，转好段的起点早于提交，
    // 只按段起点算会在提交的下一帧就放手——同一拍可能落下两发 GCD。
    private bool GcdQueueProvablyMissed(in ActionAttempt attempt, long nowMs)
        => _gcdReadySinceMs is { } readySince
            && nowMs - Math.Max(readySince, attempt.SubmittedAtMs) >= GcdQueueMissGraceMs;

    // publication 换 generation：只清事件消费集（执行历史与已结束的 attempt 保留，供跨 publication 诊断）。
    public void Reset() => _consumedEvents.Clear();

    // 提交起点入执行历史（Submitted；优先级请求路径上此时尚无绑定记录）。
    public void RecordSubmitted(ActionAttempt attempt, long occurredAtMs) =>
        Record(new(++_historySequence, attempt.Id, null, attempt.ActionKey, attempt.ActualId, attempt.ActorId, attempt.TargetObjectId, attempt.TargetLocationYalms, occurredAtMs, ExecutionHistoryState.Submitted, ExecutionEvidenceKind.RequestAccepted));

    // 结束状态入执行历史；requestId 是该 attempt 绑定的优先级请求（没绑定为 null）。
    //
    // **终态事实唯一或不丢信息**（计划 §5.4 的第二个宿主回归）。
    //
    // 缺陷形态：`Transition` 在改状态那一刻已经写下一条带 `EffectiveAtMs` 的终态记录
    // （`RecordTransition`，它给得出"效果何时发生"），而编排层随后在这里补写第二条终态记录
    // （它给得出请求绑定，但**不带生效时刻**）。两条同 attempt、同终态、`Sequence` 不同，
    // 而 `RecentActionUse.Find` 只取 `Sequence` 更大的那条 ⇒ 它恰好选中丢掉了 `EffectiveAtMs` 的那一条，
    // "效果何时发生"在最需要它的地方消失。
    //
    // 为什么**不**把两条并成一条：`RecordTransition` 与这里各自携带的事实并不同源——
    // 前者带生效时刻、`OccurredAtMs` 取自 attempt 的提交时刻；后者带请求绑定、`OccurredAtMs`
    // 是结算时刻（分离结算那条路径上正是 `_settleAtMs`，`DetachedSettlementClockTests` 就钉着它）。
    // 硬并会把其中一栏改成猜的。这里改为**把生效时刻传播过来**：补写的这一条先从同一 attempt
    // 的既有终态记录里继承 `EffectiveAtMs`，于是无论 `Find` 选中哪一条，生效时刻都在。
    public void RecordTerminal(ActionAttempt attempt, RequestId? requestId, long occurredAtMs, ActionAttemptState state)
    {
        var effectiveAtMs = EffectiveAtMsOf(attempt.Id, HistoryStateOf(state));
        Record(new(
            ++_historySequence,
            attempt.Id,
            requestId,
            attempt.ActionKey,
            attempt.ActualId,
            attempt.ActorId,
            attempt.TargetObjectId,
            attempt.TargetLocationYalms,
            occurredAtMs,
            HistoryStateOf(state),
            EvidenceOf(state))
        {
            EffectiveAtMs = effectiveAtMs
        });
    }

    // 同一 attempt 已有终态记录里记下的生效时刻；没有可继承的（或它本来就是未知）时返回未知哨兵。
    private long EffectiveAtMsOf(AttemptId id, ExecutionHistoryState state)
    {
        var items = _history.Items;
        for (var index = items.Count - 1; index >= 0; index--)
        {
            var entry = items[index];
            if (entry.AttemptId != id || entry.State != state)
                continue;
            return entry.EffectiveAtMs;
        }
        return ExecutionHistoryEntry.UnknownEffectiveAtMs;
    }

    /// <summary>
    /// 状态转移也记一条历史，**并把生效时刻带上**。
    ///
    /// <para>
    /// 这是三时刻链的中段在宿主侧的落点。以前 `Transition` 只改 attempt 状态，
    /// 不写历史 ⇒ `ExecutionHistoryEntry` 里没有"效果何时发生"这个事实，
    /// 于是规划侧只能把它猜成提交时刻或者留未知——而两者都不是事实。
    /// </para>
    /// </summary>
    private void RecordTransition(in ActionAttempt attempt, ActionAttemptState state, ContractErrorCode evidence, long effectiveAtMs)
    {
        Record(new(
            ++_historySequence,
            attempt.Id,
            null,
            attempt.ActionKey,
            attempt.ActualId,
            attempt.ActorId,
            attempt.TargetObjectId,
            attempt.TargetLocationYalms,
            // `OccurredAtMs` 是"这条记录生成的时刻"；生效时刻另列一栏，
            // 因为两者在超时/取消那几条边上并不相同。
            effectiveAtMs == ExecutionHistoryEntry.UnknownEffectiveAtMs ? attempt.SubmittedAtMs : effectiveAtMs,
            HistoryStateOf(state),
            EvidenceOf(state))
        {
            EffectiveAtMs = effectiveAtMs
        });
    }
    private void Record(ExecutionHistoryEntry entry)
    {
        // 容量满丢最旧并推进截断窗口（供作者判断"查不到 ≠ 没发生"）。
        //
        // 这里只做"取更大值"这一件事，不再加"时间戳为 0 / 为负就跳过"的守卫。两个理由：
        // 一，那个守卫修不了这个字段真正会坏的方式——截断窗口停滞的成因是**写进来的时刻本身是 0**
        // （分离结算曾经把 `default(CombatFrame)` 的 0 当成结算时刻），守卫只会把它掩盖成"还没截断过"，
        // 正是它该报警的时候；成因已经在 CombatScheduler.BeginDetachedSettlement 那里修掉了。
        // 二，时间戳的合法域里没有"缺失"这个取值：整条调度链的时刻来自 `frame.Header.SampledAtMs`
        // （插件启动以来的单调毫秒，非负），attempt 必须先有一帧才可能存在。所以这里既不需要负数钳制，
        // 也不需要"0 表示没有"这种约定——`CutoffMs` 的 0 只说明"还没裁剪过"，它从不参与数值比较。
        //
        // 为什么写成 `Math.Max` 而不是直接赋值：**这是一个水位，不是当前队头**。今天窗口里的时刻恰好
        // 也是按插入序递增的（`Expire`/`CancelSubmitted`/`Correlate` 传进来的都是当帧或更晚的时刻），
        // 所以两种写法结果一样、`Max` 一次也不生效；它只在"有调用方把更旧的帧交进结算"时才开始起作用
        // ——今天没有这样的调用方（`Stop(rotation, frame)` 的唯一生产调用者传的是 `LastFrame`）。
        // 也就是说它是**为将来那个调用方留的水位**，不是当下在防某个活着的失败模式。
        if (_history.Count == _historyCapacity)
            _historyCutoffMs = Math.Max(_historyCutoffMs, _history.Oldest.OccurredAtMs);
        _history.Add(entry);
    }

    // attempt 只从 Submitted 转换一次，已结束的不会重复结算。
    private void Transition(int index, ActionAttemptState state, ContractErrorCode evidence, long effectiveAtMs, AttemptTransitioned onTransitioned)
    {
        var attempt = _attempts[index];
        if (attempt.State != ActionAttemptState.Submitted)
            return;
        _attempts[index] = attempt with { State = state };
        // 三时刻的中段在这里落地：生效时刻随这条状态转移记录一起进历史，
        // 否则规划侧只能猜（P2-WP5 的宿主侧缺口）。
        RecordTransition(attempt, state, evidence, effectiveAtMs);
        onTransitioned(index, state, evidence);
    }

    // 事件 → attempt 的关联（计划 §5.4 的第一个宿主回归）。
    //
    // **旧实现按 `attempt.TargetObjectId is null || item.TargetObjectId is null || 相等` 通配**：
    // 只要有一侧没写目标就当成"可能匹配"，于是一个同 batch 里针对 A 目标的失败事件，
    // 可以去结算那条其实是打给 B 目标、只是 target 恰好缺失的 attempt——两发不同的动作互相串单。
    // null 有时是**合法缺信息**（地面目标、宿主解析不出 ObjectId），所以不能一律拒绝；
    // 这里的策略是**先精确、后退一步且必须唯一**：
    //   ① 先找目标完全相等（两侧都非 null 且相等）的候选——有就直接用，歧义为零；
    //   ② 没有精确候选时，才允许"至少一侧缺目标"的候选，且**必须恰好一个**，
    //      两个以上就返回 -1 不猜（`Correlate` 会把它记成 `External`，那正是"我没法归因"该有的样子）。
    private int FindMatchingAttempt(CombatEvent item, ReadOnlySpan<CombatEvent> batch, long epoch)
    {
        var exact = -1;
        var wildcard = -1;
        var wildcardCount = 0;
        for (var index = 0; index < _attempts.Count; index++)
        {
            var attempt = _attempts[index];
            if (attempt.State != ActionAttemptState.Submitted
                || attempt.Id.Epoch != epoch
                || item.SourceSequence <= (ulong)attempt.SubmittedAfterEventSequence
                || attempt.ActorId != item.ActorObjectId
                || attempt.ActualId != item.ActionId)
                continue;
            if (attempt.TargetObjectId is { } attemptTarget && item.TargetObjectId is { } eventTarget)
            {
                if (attemptTarget != eventTarget)
                    continue;
                if (exact < 0)
                    exact = index;
                continue;
            }
            wildcardCount++;
            if (wildcard < 0)
                wildcard = index;
        }

        // 精确候选优先；没有精确候选才看"缺信息"那一档，而且只在它唯一时采纳。
        var candidate = exact >= 0 ? exact : wildcardCount == 1 ? wildcard : -1;
        return candidate >= 0 && IsUnambiguous(attempt: _attempts[candidate], item, batch) ? candidate : -1;
    }

    // 同一 batch 对同一 attempt 同时给出成功和失败证据时，不猜它到底成没成。
    private static bool IsUnambiguous(in ActionAttempt attempt, CombatEvent item, ReadOnlySpan<CombatEvent> batch)
    {
        for (var eventIndex = 0; eventIndex < batch.Length; eventIndex++)
        {
            var other = batch[eventIndex];
            if (other.SourceSequence <= (ulong)attempt.SubmittedAfterEventSequence || other.ActorObjectId != attempt.ActorId || other.ActionId != attempt.ActualId)
                continue;
            if ((other.ErrorCode != ContractErrorCode.None) != (item.ErrorCode != ContractErrorCode.None))
                return false;
        }
        return true;
    }

    private static ExecutionHistoryState HistoryStateOf(ActionAttemptState state) => state switch
    {
        ActionAttemptState.Confirmed => ExecutionHistoryState.Confirmed,
        ActionAttemptState.Rejected => ExecutionHistoryState.Rejected,
        ActionAttemptState.TimedOut => ExecutionHistoryState.TimedOut,
        ActionAttemptState.Cancelled => ExecutionHistoryState.Cancelled,
        _ => ExecutionHistoryState.Submitted
    };

    // 状态机的证据来源：确认来自战果观察，拒绝/提交发生在"宿主已接受请求"之后，超时/取消由宿主判定。
    private static ExecutionEvidenceKind EvidenceOf(ActionAttemptState state) => state switch
    {
        ActionAttemptState.Confirmed => ExecutionEvidenceKind.ActionEffect,
        ActionAttemptState.TimedOut => ExecutionEvidenceKind.HostTimeout,
        ActionAttemptState.Cancelled => ExecutionEvidenceKind.HostCancellation,
        _ => ExecutionEvidenceKind.RequestAccepted
    };
}
