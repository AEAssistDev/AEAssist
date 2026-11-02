namespace AEAssist.ACR.Shared.Planning.Jobs.Bard;

/// <summary>
/// "当前状态 → 下一个时刻"的**事件表**：这一刻到底发生了什么、其中哪一类最先结算。
///
/// <para>
/// 它存在的理由是一个具体的缺陷：推进走到哪一刻算对了，但"这一刻是什么事件"没算。
/// 旧实现把每个推进都写成 <see cref="PlanEventKind.GcdReady"/>——于是同刻多类事件在
/// 推演里退化成同一类，<see cref="PlanEventOrder"/> 那份总序**在推进路径上根本没有消费者**。
/// 契约里"同刻按种类序结算"这句话因此只对测试成立、对搜索不成立。
/// </para>
/// <para>
/// <b>规则只有一个来源</b>：本类型只做"读状态、算到期时刻、贴上种类"，
/// 种类一律取自 <see cref="PlanEventKind"/> 既有那些类（见 <see cref="PlanEventOrder.KindCount"/>），
/// 先后一律问 <see cref="PlanEventOrder"/>。
/// 它不排自己的序，也不新增种类——否则就是第二份契约。
/// </para>
/// <para>
/// <b>两遍走同一份规则</b>：第一遍只找最早时刻，第二遍只收该时刻的事件。
/// 两遍共用一个 <see cref="Accumulator"/> 与一个 <see cref="Walk"/>，所以"找到的时刻"
/// 与"收到的那些事件"不可能来自两套规则——那种分叉会造成"推进到一个没有任何事件发生的时刻"，
/// 而它看起来只是一次多余的空转。
/// </para>
/// </summary>
public static class BardEventSchedule
{
    /// <summary>
    /// 解出下一个事件：返回全序**最靠前**的那一个键（时刻取自该时刻，种类取自该时刻最先结算的那类）。
    ///
    /// <para>
    /// 严格晚于 <see cref="PlannerState.NowMs"/>：零推进会让搜索在原地打转，而"原地不动"不是一个事件。
    /// 没有未来事件时返回 <c>false</c>，并且不产生任何键。
    /// </para>
    /// </summary>
    public static bool TryResolve(in PlannerState state, long horizonMs, out PlanEventKey atMs)
    {
        var earliest = FindEarliest(state, horizonMs);
        if (!PlannerClock.IsKnown(earliest))
        {
            atMs = default;
            return false;
        }

        var at = new Accumulator
        {
            NowMs = state.NowMs,
            Earliest = PlannerClock.UnknownMs,
            OnlyDueAt = earliest
        };
        Walk(state, horizonMs, ref at);

        // 第一遍就是从这份规则里拿到 earliest 的，所以第二遍必然至少收到一个事件。
        // 万一没有（例如有人改了 Walk 却只改了一边），宁可返回 false 也不要编一个种类出来。
        if (!at.HasEarliestKind)
        {
            atMs = default;
            return false;
        }

        atMs = PlanEventOrder.Key(earliest, at.EarliestKind, at.EarliestSourceOrdinal);
        return true;
    }

    /// <summary>
    /// 收下某一时刻**全部**发生的事件，按 <see cref="PlanEventOrder"/> 的总序排好。
    ///
    /// <para>
    /// 这是给观测用的（测试与诊断）：清单本身证明"这一刻确实有多类事件同时发生"，
    /// 而内核只需要其中最早那一类（见 <see cref="TryResolve"/>）。
    /// </para>
    /// <para>
    /// <b>缓冲不够时置 <paramref name="truncated"/>，而且丢的一定是总序尾部。</b>
    /// 这条保证曾经是假的：文档写着"先排序后截断"，代码却是先按 <c>Walk</c> 的顺序填满
    /// 再排（<see cref="PlanEventOrder.Sort"/> 只作用于 <c>destination[..Written]</c>），
    /// 于是缓冲不够时丢掉的是"最后被走到的那几条"而不是总序尾部——诊断清单可能丢掉
    /// **最早**那个键，而文档还声称不会。执行评审实测发现了这一点。
    /// </para>
    /// <para>
    /// 现在改为**按总序插入**：每收一个键就用
    /// <see cref="PlanEventOrder.Compare(in PlanEventKey, in PlanEventKey)"/> 找到它该在的位置，
    /// 把已收的后面几条挪一格；缓冲满时只有新键排在**已有尾部之前**才挤掉尾部，
    /// 否则直接丢新键。于是"留下来的总是最小的那些"与"留下来的有序"是同一件事，
    /// 两条都不再依赖填充顺序。
    /// </para>
    /// </summary>
    public static int CollectAt(
        in PlannerState state,
        long dueAtMs,
        long horizonMs,
        Span<PlanEventKey> destination,
        out bool truncated)
    {
        var at = new Accumulator
        {
            NowMs = state.NowMs,
            Earliest = PlannerClock.UnknownMs,
            OnlyDueAt = dueAtMs,
            Buffer = destination
        };
        Walk(state, horizonMs, ref at);

        truncated = at.Truncated;
        return at.Written;
    }

    private static long FindEarliest(in PlannerState state, long horizonMs)
    {
        var at = new Accumulator
        {
            NowMs = state.NowMs,
            Earliest = PlannerClock.UnknownMs,
            OnlyDueAt = PlannerClock.UnknownMs
        };
        Walk(state, horizonMs, ref at);
        return at.Earliest;
    }

    /// <summary>
    /// 规则表：把状态里所有"会在未来某一刻发生"的东西各报一次。
    ///
    /// <para>
    /// 每一行都对应 <see cref="PlanEventKind"/> 里一个真实种类，没有"通用到期"这种偷懒写法——
    /// 因为种类决定同刻次序，而次序决定推演结果。
    /// </para>
    /// </summary>
    private static void Walk(in PlannerState state, long horizonMs, ref Accumulator at)
    {
        // 读条结束（最早结算的机制事件之一：读条完了才谈得上别的）。
        if (state.CastRemainingMs > 0)
            at.Offer(state.NowMs + state.CastRemainingMs, PlanEventKind.CastFinished, state.CastActionId);

        // 动画锁结束。
        if (state.AnimationLockRemainingMs > 0)
            at.Offer(state.NowMs + state.AnimationLockRemainingMs, PlanEventKind.AnimationLockEnded, 0);

        // GCD 就绪。
        if (state.GcdRemainingMs > 0)
            at.Offer(state.NowMs + state.GcdRemainingMs, PlanEventKind.GcdReady, 0);

        // 每一组复唱恢复一层。来源序号用组下标：同刻多组恢复时它给出稳定的先后，
        // 而"哪一组先"在机制上无差别，只要不是随机的。
        for (var index = 0; index < state.RecastGroupCount; index++)
        {
            var slot = state.RecastGroups[index];
            if (slot.Charges >= slot.MaxCharges || !PlannerClock.IsKnown(slot.NextChargeAtMs))
                continue;
            at.Offer(slot.NextChargeAtMs, PlanEventKind.ChargeRestored, index);
        }

        // 战歌到期是"自己身上的一个 buff 到期"，不是别的什么：用 BuffExpired，与
        // Muse/Ethos 到期同类（三者都是自己身上的计时器到点）。
        if (BardMechanics.SongOf(state) != 0)
        {
            var songRemaining = BardMechanics.GaugeOf(state, PlanGaugeField.SongRemainingMs);
            if (songRemaining > 0)
                at.Offer(state.NowMs + songRemaining, PlanEventKind.BuffExpired, 0);
        }

        var museRemaining = BardMechanics.GaugeOf(state, PlanGaugeField.MuseRemainingMs);
        if (museRemaining > 0)
            at.Offer(state.NowMs + museRemaining, PlanEventKind.BuffExpired, 0);

        var ethosRemaining = BardMechanics.GaugeOf(state, PlanGaugeField.EthosRemainingMs);
        if (ethosRemaining > 0)
            at.Offer(state.NowMs + ethosRemaining, PlanEventKind.BuffExpired, 0);

        // 义务截止点：P2-WP2 起有生产者。**每一条未满足的义务**各报一个截止时刻，
        // 来源序号用义务槽位下标（同刻多条截止时给出稳定先后，机制上无差别）。
        //
        // 它必须进事件表：`PlanEventKind.ObligationDeadline` 没有生产者时，
        // "必须在某一刻之前做完"这件事在推进路径上完全不存在——等待生成器拿不到那个时刻，
        // 搜索也就永远不会把它当成一个"该停下来做别的事"的边界。
        for (var index = 0; index < state.ObligationCount; index++)
        {
            var obligation = state.Obligations[index];
            if (obligation.IsSatisfied)
                continue;
            at.Offer(obligation.EndMs, PlanEventKind.ObligationDeadline, index);
        }
        // 战斗终止：最先结算的一类，与契约一致（同刻的真实事件都给它们让路）。
        if (PlannerClock.IsKnown(state.CombatEndMs))
            at.Offer(state.CombatEndMs, PlanEventKind.CombatTerminal, 0);

        // 开怪时刻：倒计时期间**唯一**能把"等到开怪再出招"表示出来的边界。
        //
        // 收在这里的理由与义务截止点逐字相同：没有生产者时那件事在推进路径上不存在。
        // 差别是它缺得更彻底——`PullAtMs` 是**推导出来的**（`NowMs + CountdownRemainingMs`），
        // 不是状态里一个独立的计时器，所以谁也没想起来给它报一个边界。
        //
        // 读数与两种被否掉的改法写在 `PlanEventKind.PullBoundary` 的文档里：
        // 节点预算抬 80 倍、加成价值按开怪起算，两种改法都逐位不变。
        //
        // **归零之后不再报**：`CountdownRemainingMs == 0` 时那个"边界"就是现在，
        // 而 `Offer` 本来就挡 `dueAtMs <= NowMs`；`InCountdown` 为 false 时整段跳过，
        // 于是战斗中这一步不产生任何事件、与改动前逐位一致。
        if (state.InCountdown && PlannerClock.IsKnown(state.PullAtMs))
            at.Offer(state.PullAtMs, PlanEventKind.PullBoundary, 0);

        // 时间轴事件（已知的伤害 / 击退 / 可攻击区间 / 阶段切换 / 战斗终点）。
        //
        // **这一段是"填了但没人读"的修复点。** 在此之前 `PlannerState.TimelineEvents`
        // 在全仓没有任何生产写入者，也没有任何消费者：世界把时间轴填进状态，
        // 推进路径却只读状态自带的计时器，于是"已知的环境事件影响决策"这句话
        // 在推进路径上完全不存在——事件表再密也不会改变搜索。
        //
        // 收在这里而不是收进 `BardMechanics.NextGaugeEventMs`，是因为后者回答的问题是
        // "即使什么都不按也会发生的事"，而时间轴事件**正是**这一类；但推进路径
        // （`AdvanceToNextEvent`）走的是本类型，所以把入口放这里才是唯一落点。
        // `BardMechanics` 那边仍然不需要读——`AdvanceTo` 的 `while` 循环以 `toMs` 封顶，
        // 内核落到这里给出的时刻后自然会停在该时刻。
        for (var index = 0; index < state.TimelineEventCount; index++)
        {
            var scheduled = state.TimelineEvents[index];
            if (!scheduled.IsUsed)
                continue;

            // 来源序号用事件下标（区间还多用一个 +1 表示"关闭那一端"）：
            // 同刻同类多来源时给出稳定先后，而"哪一个先"在机制上无差别。
            switch (scheduled.Kind)
            {
                case PlanTimelineEventKind.Damage:
                    at.Offer(scheduled.AtMs, PlanEventKind.DamageTaken, index);
                    break;

                case PlanTimelineEventKind.Knockback:
                    at.Offer(scheduled.AtMs, PlanEventKind.Knockback, index);
                    break;

                case PlanTimelineEventKind.PhaseChange:
                    at.Offer(scheduled.AtMs, PlanEventKind.PhaseChanged, index);
                    break;

                case PlanTimelineEventKind.TargetableWindow:
                    // 两端都要报：只报开启端的话，推进路径永远不会停在窗口关闭那一刻，
                    // 于是"这段时间打不了"只在窗口**开头**成立一次，之后照打不误。
                    at.Offer(scheduled.AtMs, PlanEventKind.EnemyTargetabilityChanged, index * 2);
                    if (PlannerClock.IsKnown(scheduled.EndMs))
                        at.Offer(scheduled.EndMs, PlanEventKind.EnemyTargetabilityChanged, index * 2 + 1);
                    break;

                case PlanTimelineEventKind.UntargetableWindow:
                    // 与上面同一条理由的两端，方向相反：这一段是"打不到"。
                    //
                    // **必须停在这两端上**，否则"20 秒后升空 8 秒"这条声明对推进路径不可见：
                    // 搜索会一路连推几十个 GCD 越过整个窗口，等落到窗口里才发现没有合法动作，
                    // 而那时"提前把爆发花掉"的可选方案早就被推过去了。
                    at.Offer(scheduled.AtMs, PlanEventKind.EnemyTargetabilityChanged, index * 2);
                    if (PlannerClock.IsKnown(scheduled.EndMs))
                        at.Offer(scheduled.EndMs, PlanEventKind.EnemyTargetabilityChanged, index * 2 + 1);
                    break;

                case PlanTimelineEventKind.ActionLockWindow:
                    // 锁行动也停两端。种类上归到 `PhaseChanged` 是刻意的：锁的来源通常是阶段性的
                    // 不可行动（过场、被击倒），而 `PlanEventKind` 里没有单独的"锁"那一格，
                    // 补一格要同时动 `PlanEventOrder.KindCount` 与总序，收益只有读数上一个名字。
                    // 落到这一格的效果是对的：推进路径停在这里，`IsLegal` 在那里按锁窗口拒绝动作。
                    at.Offer(scheduled.AtMs, PlanEventKind.PhaseChanged, index * 2);
                    if (PlannerClock.IsKnown(scheduled.EndMs))
                        at.Offer(scheduled.EndMs, PlanEventKind.PhaseChanged, index * 2 + 1);
                    break;

                case PlanTimelineEventKind.CombatEnd:
                    at.Offer(scheduled.AtMs, PlanEventKind.CombatTerminal, index);
                    break;

                case PlanTimelineEventKind.None:
                    break;
            }
        }

        // 视界边界是**派生**边界，不是一个机制事件；契约里 `WaitBoundary` 正是"派生事件"那一格，
        // 且它在总序里排最后——同刻的真实机制事件先结算完，边界最后收尾，这是对的读法。
        if (PlannerClock.IsKnown(horizonMs))
            at.Offer(horizonMs, PlanEventKind.WaitBoundary, 0);
    }

    /// <summary>
    /// 规则表与结果之间的唯一通道：每一行规则都只调 <see cref="Offer"/>，于是
    /// "最早时刻"与"该时刻最早种类"必然出自同一批候选。
    /// </summary>
    private ref struct Accumulator
    {
        public long NowMs;
        public long Earliest;
        public long OnlyDueAt;
        public PlanEventKind EarliestKind;
        public int EarliestSourceOrdinal;
        public bool HasEarliestKind;
        public Span<PlanEventKey> Buffer;
        public int Written;
        public bool Truncated;

        public void Offer(long dueAtMs, PlanEventKind kind, int sourceOrdinal)
        {
            // 只认**严格未来**：零推进不是事件，过去更不是。
            if (!PlannerClock.IsKnown(dueAtMs) || dueAtMs <= NowMs)
                return;

            if (!PlannerClock.IsKnown(Earliest) || dueAtMs < Earliest)
                Earliest = dueAtMs;

            if (!PlannerClock.IsKnown(OnlyDueAt) || dueAtMs != OnlyDueAt)
                return;

            // 内核要报的是这一刻**最先结算**的那一类；同类的多个来源按来源序号取小。
            if (!HasEarliestKind
                || PlanEventOrder.OrderOf(kind) < PlanEventOrder.OrderOf(EarliestKind)
                || (kind == EarliestKind && sourceOrdinal < EarliestSourceOrdinal))
            {
                EarliestKind = kind;
                EarliestSourceOrdinal = sourceOrdinal;
                HasEarliestKind = true;
            }

            if (Buffer.IsEmpty)
                return;

            // **按总序插入，而不是"填满再排"。**
            //
            // 旧写法先 Append、最后一次性 `Sort`，于是缓冲满时丢掉的是"最后被走到的那几条"，
            // 而文档却说"截断只丢尾部"——两条不是一回事，诊断清单因此可能丢掉最早的键。
            // 插入法让"留下来的最小"与"留下来的有序"变成同一条不变式，且不依赖填充顺序。
            var key = PlanEventOrder.Key(dueAtMs, kind, sourceOrdinal);
            if (Written < Buffer.Length)
            {
                var at = FirstIndexNotPreceding(Buffer[..Written], key);
                for (var move = Written; move > at; move--)
                    Buffer[move] = Buffer[move - 1];
                Buffer[at] = key;
                Written++;
                return;
            }

            // 满了：只有严格排在当前尾部之前才值得挤进去，否则新键比已有的都靠后，直接丢。
            Truncated = true;
            if (PlanEventOrder.Compare(key, Buffer[Written - 1]) >= 0)
                return;

            var position = FirstIndexNotPreceding(Buffer[..Written], key);
            for (var move = Written - 1; move > position; move--)
                Buffer[move] = Buffer[move - 1];
            Buffer[position] = key;
        }

        /// <summary>
        /// 第一个**不排在 <paramref name="key"/> 之前**的已收位置（即插入点）。
        ///
        /// <para>
        /// 用 <see cref="PlanEventOrder.Compare(in PlanEventKey, in PlanEventKey)"/> 而不是自己比三元组：
        /// 总序的唯一出处是 <see cref="PlanEventOrder"/>，这里再写一遍就是第二份契约。
        /// </para>
        /// </summary>
        private static int FirstIndexNotPreceding(ReadOnlySpan<PlanEventKey> written, PlanEventKey key)
        {
            var index = 0;
            while (index < written.Length && PlanEventOrder.Compare(written[index], key) < 0)
                index++;
            return index;
        }
    }

}
