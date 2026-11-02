using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
// Contracts 里也有一个同名枚举，这里要的是 MemApi 的那个（与 BardScenarioController 的别名口径一致）。
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.Simulation;

// 时基与推进：`SimulatedCombatWorld` 的这一部分。
public sealed partial class SimulatedCombatWorld
{
    // ── 时基 ────────────────────────────────────────────────────────

    /// <summary>模拟环境的唯一时基，供宿主替换掉 `IClock` 单例。</summary>
    public IClock Clock => _clock;

    public long MonotonicTimeMs => _clock.ElapsedMs;

    /// <summary>
    /// **战斗开始至今**的毫秒数：只在 `IsInCombat` 时累加，`Reset` 归零。
    ///
    /// 为什么不直接用 `_clock.ElapsedMs`：它是敌人开始掉血之前的**倒计时**也在走的时间。真机的
    /// 15 秒倒计时里 `InCombat` 为 false，锚世界时间会让第一个队友支援窗口
    /// （`SimulatedPartySpec.SupportStartMs`）在倒计时里被吃掉一截——"开场 5 秒后给 20 秒增伤"
    /// 变成"开场 5 秒后只剩 10 秒"。所以窗口的相位锚在**开打那一刻**，与倒计时长短无关。
    /// 它只由 `Advance` 推进（读时不补算），与 `Advance` 切多少刀无关。
    /// </summary>
    public long CombatElapsedMs { get; private set; }

    /// <summary>
    /// 推进模拟时间，并让世界里一切按时间演化的东西跟着走一步。这是唯一能改变模拟时间的入口，
    /// 推进量与渲染帧数无关。负的 deltaMs 直接抛（`VirtualClock` 那层就挡了），不做"忽略并记录"——
    /// 静默吞掉会让调用方以为时间真的走了。
    ///
    /// 演化顺序（它决定同一次 Advance 里多个读数的一致性）：
    ///   虚拟时钟 → 时间轴窗口 → 复唱组 → 动画锁 → 咏唱 → 状态剩余 → 量谱 → 道具复唱。
    /// 队友伤害按**这一段开始那一刻**的团辅倍率累计（`AdvanceParty` 在时钟推进之后、其余演化之前取值），
    /// 所以"这一发挂上的团辅"从下一次推进开始计时。
    /// GCD 剩余与充能层数都是复唱组的**派生量**（见 `RecastState`），所以不单列一步——那正是
    /// "同一批事实两个答案"最容易被写出来的地方。血量**不在这里**变：它只按场景声明的伤害/治疗
    /// 增减（`ApplyDamage`/`ApplyHeal`），世界不做伤害公式（那需要属性/威力/暴击数据，出界了）。
    /// </summary>
    public long Advance(long deltaMs)
    {
        // 队列里那一发的放出时刻必须**精确落在它自己的毫秒上**，不能等这一段推进走完再放。
        // 不切这一刀，放出时刻会晚到这段末尾：一次 200 ms 的推进能让冷却只剩 20 ms 的动作晚 180 ms 落地，
        // 而调用方按"推进一次 = 世界走一步"读结果时，看到的是一发凭空的迟到。
        //
        // 切法：先推进到下一条车道的放出时刻（跑完整套演化），放出来，再推进剩下的部分。
        // 两条车道各切各的——它们互不等待，一次推进里可能先后放出两发。
        // 循环必然终止：`FireQueued` 先把车道清空再提交，而提交用 `allowQueue: false`，
        // 不会把同一发再排回去，所以每一轮至少放出一发并清空一条车道。
        var remaining = deltaMs;
        while (true)
        {
            var nextFire = EarliestFireAtMs();
            if (nextFire < 0)
                return AdvanceCore(remaining);

            var untilFire = nextFire - _clock.ElapsedMs;
            if (untilFire > remaining)
                return AdvanceCore(remaining);

            if (untilFire > 0)
            {
                AdvanceCore(untilFire);
                remaining -= untilFire;
            }

            // 到点了：把此刻该放的那些放出来（可能两条车道同时到点）。
            FireDueQueued();
        }
    }

    // 放出现在就到点的那几发。两条车道各自判定——它们在真机上本来就不是同一扇门。
    private void FireDueQueued()
    {
        if (_hasQueuedGcd && _queuedGcd.FireAtMs <= _clock.ElapsedMs)
            FireQueued(SimulatedActionKind.Gcd);
        if (_hasQueuedOgcd && _queuedOgcd.FireAtMs <= _clock.ElapsedMs)
            FireQueued(SimulatedActionKind.Ogcd);
    }

    private long AdvanceCore(long deltaMs)
    {
        var from = _clock.ElapsedMs;
        var now = _clock.Advance(deltaMs);
        // 战斗时间只在这段推进**处于战斗中**时走：倒计时那一段不算。它排在其它演化之前，
        // 这样同一段里的支援窗口判定（`PartySupportActive`，读 `CombatElapsedMs`）看到的是推进之后的相位。
        if (IsInCombat)
            CombatElapsedMs += deltaMs;
        // 倒计时是**时间**，不是场景常量：场景铺一个初值，之后由 `Advance` 推它。
        // 归零后停在 0（"变 null"是宿主/场景的事，世界不替它决定那一刻）。
        // 少了这一步，"15 秒倒计时"在模拟器里永远停在 15000，起手的倒计时锚点（`countdown: 1_500`）
        // 一次都到不了——`--ai-run` 的倒计时阶段就只看得到"归零那一帧"。
        AdvanceCountdown(deltaMs);
        // 队伍抽象排在最先：它读的是"这一段开始时"的团辅状态（提交发生在 Advance 之前）。
        AdvanceParty(from, now);
        // 时间轴窗口排在其余演化**之前**：这一步里的 DoT 跳伤与复唱要看到同一份"能不能打"。
        AdvanceSchedule(from, now);
        AdvanceRecasts(deltaMs);
        _animationLockMs = MathF.Max(0f, _animationLockMs - deltaMs);
        AdvanceCast(deltaMs);
        AdvanceStatuses(deltaMs);
        // 目标消失的收尾排在 DoT 跳伤之后：跨过消失点的那一步仍要结算消失点之前的跳。
        FinalizeTimelineTargets();
        AdvanceGauge(deltaMs, now);
        AdvanceItemRecasts(deltaMs);
        return now;
    }



    private void AdvanceCountdown(long deltaMs)
    {
        if (_encounter.CountdownRemainingMs is not > 0)
            return;
        _encounter = _encounter with
        {
            CountdownRemainingMs = Math.Max(0, _encounter.CountdownRemainingMs.Value - deltaMs)
        };
    }

    private void StartItemRecast(uint itemId, in SimulatedActionSpec spec)
    {
        var total = PerChargeOf(spec);
        var index = IndexOfKeyOrAppend(_itemRecasts, ref _itemRecastCount, itemId, ItemRecastItemIdOf,
            new ItemRecastState(itemId, total, 0), "道具复唱表");
        _itemRecasts[index] = new ItemRecastState(itemId, total, 0);
    }

    // 转好了就整条删掉，不留一条"剩余为 0"的记录（读的时候两种写法答案一样，但少一条记录少一处要对齐的地方）。
    private void AdvanceItemRecasts(long deltaMs)
    {
        var write = 0;
        for (var read = 0; read < _itemRecastCount; read++)
        {
            var state = _itemRecasts[read];
            var elapsed = state.ElapsedMs + deltaMs;
            if (elapsed >= state.TotalMs)
                continue;
            _itemRecasts[write++] = state with { ElapsedMs = elapsed };
        }
        _itemRecastCount = write;
    }

    // 道具复唱条目的下标；-1 = 这个道具不在复唱中（从没喝过，或者早就转好了）。
    private int FindItemRecast(uint itemId) =>
        IndexOfKey(_itemRecasts, _itemRecastCount, itemId, ItemRecastItemIdOf);

    // 键投影：静态 lambda，JIT 内联，不分配委托也不捕获。
    private static readonly Func<ItemRecastState, uint> ItemRecastItemIdOf = static state => state.ItemId;

    // null = 这个道具不在复唱中（从没喝过，或者早就转好了）。
    private long? ItemRecastElapsedMs(uint itemId)
    {
        var index = FindItemRecast(itemId);
        return index >= 0 ? _itemRecasts[index].ElapsedMs : null;
    }

    /// <summary>
    /// 把 DoT 全局相位设到指定毫秒；只允许在推演前调用，默认 0 不变（世界仍按 3 秒节拍归一化）。
    /// 两个消费者：B6 保真度把相位对齐到日志首跳；C5 训练扰动在训练侧给固定种子偏移。
    /// 评估路径不调用它（不传扰动时相位保持默认），所以两边的口径不混。
    /// </summary>
    public void SetDotTickPhase(long phaseMs)
    {
        var normalized = phaseMs % DotTickIntervalMs;
        if (normalized < 0)
            normalized += DotTickIntervalMs;
        _dotTickPhaseMs = normalized;
    }

    /// <summary>
    /// 这一毫秒是否落在时间轴声明的"不可选中"段里。只读 `_schedule`，不判目标：`FightWindow.Untargetable`
    /// 的语义就是"整段战斗的敌人一律选不中"（见 `FightSchedule.WindowAt`）。
    /// </summary>
    private bool IsScheduleUntargetableAt(long atMs) =>
        (_schedule.WindowAt(atMs) & FightWindow.Untargetable) != 0;

    // 倒计时递减，到期的整条删掉（`TryCopyStatuses` 里不能出现"剩余为 0"的状态，否则 ACR 会在
    // 真机永远不会出现的状态上做判断）。剩余读不到（null）表示"不知道什么时候到期"，不动它。
    private void AdvanceStatuses(long deltaMs)
    {
        // DoT 是**目标身上的全局 3 秒节拍**，不是每条 DoT 各自从施加时刻起算。真机服务器每 3 秒
        // 统一结算一次目标身上的 DoT；所以 2.9 秒时补的 DoT 在 3.0 秒就会跳第一跳，而不是等到 3 秒后。
        // 倍率/发动率仍用施加那一刻的快照（锁面板），见 `StatusRuntime`。
        var phase = _dotTickPhaseMs;
        var total = phase + deltaMs;
        var tickCount = total / DotTickIntervalMs;
        for (var tick = 1; tick <= tickCount; tick++)
        {
            var offset = (tick * DotTickIntervalMs) - phase;
            // 这一跳的**绝对时刻**：`_clock.ElapsedMs` 已经推进到这一段末尾，减回这一段起点再加偏移。
            // 目标消失/出现的时间轴边沿要按这个时刻判，不能按"这一段末尾"判。
            var tickAtMs = _clock.ElapsedMs - deltaMs + offset;
            // 这一跳只结算伤害：诗心判定挂在歌自己的 3 秒计时器上（`BardGaugeModel.AdvanceTime`），
            // 不在 DoT 跳伤循环里推进。
            for (var index = 0; index < _statusCount; index++)
            {
                var runtime = _statusRuntimes[index];
                if (!runtime.IsDot)
                    continue;
                // 这条状态在这一跳之前已经到期就不跳；正好在边界到期算最后一跳。
                if (_statuses[index].RemainingMs is { } remaining && remaining < offset)
                    continue;
                // 目标已经消失（或还没出现）的那一跳不结算：DoT 挂在目标身上，目标不在就没有这一跳。
                // 与 `FinalizeTimelineTargets` 分工——那个负责移除，这里负责"消失点之后的跳不结算"。
                if (IsTimelineTargetGoneAt(_statuses[index].TargetObjectId, tickAtMs))
                    continue;
                // 时间轴声明"目标不可选中"的那一跳不结算。与上一条守卫的分工：那个管"目标这一侧不存在"
                // （死亡/未出现/已离场），这个管"目标在、但这一刻选不中"。
                //
                // 这里判**两个层次**：全局窗（整段战斗的敌人一律选不中）与目标自己的可选中区间。
                // 只看全局窗在 m2s 上是错的：两个 boss 各自升降、区间错开，诗人在 Red Hot 升空的
                // [89570,152836) 里对它 0 次命中、同时对 Deep Blue 81 次命中。一份全局窗给不出这个答案，
                // 只能把两个 boss 一起关掉——于是目标升高之后 DoT 还在跳，`coverageExcess` 全部来自这里。
                if (IsScheduleUntargetableAt(tickAtMs))
                    continue;
                if (IsTimelineTargetUntargetableAt(_statuses[index].TargetObjectId, tickAtMs))
                    continue;
                // 源头记的是**状态 id**：跳伤害的是这条 DoT，动作只管把它挂上去（刷新可能换动作）。
                DealDamage(_statuses[index].StatusId, runtime.Potency, runtime.SnapshotMultiplier, isDot: true,
                    runtime.CriticalHitRate, runtime.CriticalHitMultiplier,
                    runtime.DirectHitRate, runtime.DirectHitMultiplier,
                    targetObjectId: _statuses[index].TargetObjectId, atMs: tickAtMs,
                    statusRemainingMs: _statuses[index].RemainingMs);
            }
        }
        _dotTickPhaseMs = total % DotTickIntervalMs;

        var write = 0;
        for (var read = 0; read < _statusCount; read++)
        {
            var status = _statuses[read];
            if (status.RemainingMs is { } remaining)
            {
                var left = remaining - deltaMs;
                if (left <= 0)
                {
                    // 到期的精确边界 = 这一段起点 + 剩余时长；不记"发现到期的那一步末尾"。
                    var expiredAtMs = _clock.ElapsedMs - deltaMs + remaining;
                    RecordStatusChangeAt(expiredAtMs, DiagnosticStatusChange.Removed,
                        status.StatusId, status.TargetObjectId, remainingMs: null);
                    // 记下"刚刚到期"这一条：`ShouldApplyStatus` 的 `RefreshOnly` 用它认
                    // "结算延迟造成的假缺失"（见 `_expiredStatusIds` 字段上的说明）。
                    // 同一趟里可能有多条一起到期（1200/1201 总是同一发施加、同一刻到期），
                    // 所以按 (目标, 状态) 逐条留一格，不能只留最后一条。
                    RecordExpiredStatus(status.StatusId, status.TargetObjectId, expiredAtMs);
                    continue;
                }

                status = status with { RemainingMs = left };
            }

            _statuses[write] = status;
            _statusRuntimes[write] = _statusRuntimes[read];
            write++;
        }
        _statusCount = write;
    }

    // 量谱演化：**只认时间，不认动作**。"歌生效时每 GCD 攒灵魂之声/诗心"是累积规则（`DeclareGaugeRules`），
    // 触发源是**提交**，不是推进——两者分工不同，别把累积写进这里，否则同一个增量会有两个触发源。
    //
    // 具体怎么推由那个职业的量谱模型说（`JobGaugeModel.AdvanceTime`）：诗人是"歌剩余递减、归零就结束歌"，
    // 别的职业可能是"什么都不做"。世界这一层只负责在正确的**时机**叫它。
    //
    // 读时不补算：与其余演化步骤同一条口径——只有 `Advance` 会改量谱，未推进时它逐字段不变。
}

