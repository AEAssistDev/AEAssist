using AEAssist4.CombatRoutine.Ai.Planning;
namespace AEAssist.ACR.BardAI.Bard;

/// <summary>"当前状态 → 下一个时刻"的事件表：这一刻发生了什么、其中哪一类最先结算。</summary>
/// <para>规则只有一个来源：本类型只做「读状态、算到期时刻、贴上种类」，种类一律取自 <see cref="PlanEventKind"/> 既有那些类，先后一律问 <see cref="PlanEventOrder"/>，
/// 不排自己的序、也不新增种类。把每个推进都写成 <see cref="PlanEventKind.GcdReady"/> 会让同刻多类事件在推演里退化成同一类，总序在推进路径上就没有消费者。</para>
/// <para>两遍走同一份规则：第一遍只找最早时刻，第二遍只收该时刻的事件；两遍共用一个 <see cref="Accumulator"/> 与一个 <see cref="Walk"/>，
/// 于是「找到的时刻」与「收到的那些事件」不可能来自两套规则——那种分叉会造成「推进到一个没有任何事件发生的时刻」。</para>
public static class BardEventSchedule
{
    /// <summary>解出下一个事件：返回全序最靠前的那个键（时刻取自该时刻，种类取自该时刻最先结算的那类）。</summary>
    /// <para>严格晚于 <see cref="PlannerState.NowMs"/>：零推进会让搜索在原地打转，而「原地不动」不是一个事件。没有未来事件时返回 <c>false</c>，并且不产生任何键。</para>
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

        // 第一遍就是从这份规则里拿到 earliest 的，所以第二遍必然至少收到一个事件。万一没有（有人改了 Walk 却只改了一边），
        // 宁可返回 false 也不要编一个种类出来。
        if (!at.HasEarliestKind)
        {
            atMs = default;
            return false;
        }

        atMs = PlanEventOrder.Key(earliest, at.EarliestKind, at.EarliestSourceOrdinal);
        return true;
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

    /// <summary>规则表：把状态里所有「会在未来某一刻发生」的东西各报一次。</summary>
    /// <para>每一行都对应 <see cref="PlanEventKind"/> 里一个真实种类，没有「通用到期」这种偷懒写法——种类决定同刻次序，而次序决定推演结果。</para>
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

        // 每一组复唱恢复一层。来源序号用组下标：同刻多组恢复时给出稳定的先后，而「哪一组先」在机制上无差别，只要不是随机的。
        for (var index = 0; index < state.RecastGroupCount; index++)
        {
            var slot = state.RecastGroups[index];
            if (slot.Charges >= slot.MaxCharges || !PlannerClock.IsKnown(slot.NextChargeAtMs))
                continue;
            at.Offer(slot.NextChargeAtMs, PlanEventKind.ChargeRestored, index);
        }

        // 战歌到期是「自己身上的一个 buff 到期」：用 BuffExpired，与 Muse/Ethos 到期同类（三者都是自己身上的计时器到点）。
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

        // 义务截止点：每一条未满足的义务各报一个截止时刻，来源序号用义务槽位下标（同刻多条截止时给出稳定先后）。
        // 它必须进事件表：`PlanEventKind.ObligationDeadline` 没有生产者时，「必须在某一刻之前做完」在推进路径上完全不存在——
        // 等待生成器拿不到那个时刻，搜索也就永远不会把它当成一个「该停下来做别的事」的边界。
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

        // 开怪时刻：倒计时期间唯一能把「等到开怪再出招」表示出来的边界。`PullAtMs` 是推导出来的（`NowMs + CountdownRemainingMs`），
        // 没有任何东西会自动给它报一个边界。归零之后不报：`Offer` 本来就挡 `dueAtMs <= NowMs`，`InCountdown` 为 false 时整段跳过。
        if (state.InCountdown && PlannerClock.IsKnown(state.PullAtMs))
            at.Offer(state.PullAtMs, PlanEventKind.PullBoundary, 0);

        // 时间轴事件（已知的伤害 / 击退 / 可攻击区间 / 阶段切换 / 战斗终点）。它们必须真正进入推进路径：
        // 没有生产写入者时，「已知的环境事件影响决策」这句话在推进路径上完全不存在。收在这里而不是 `BardMechanics.NextGaugeEventMs`，
        // 是因为推进路径（`AdvanceToNextEvent`）走的是本类型；`AdvanceTo` 的 `while` 循环以 `toMs` 封顶，内核落到这里给出的时刻后自然停在那一刻。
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
                    // 两端都要报：只报开启端的话，推进路径永远不会停在窗口关闭那一刻，于是「这段时间打不了」只在窗口开头成立一次。
                    at.Offer(scheduled.AtMs, PlanEventKind.EnemyTargetabilityChanged, index * 2);
                    if (PlannerClock.IsKnown(scheduled.EndMs))
                        at.Offer(scheduled.EndMs, PlanEventKind.EnemyTargetabilityChanged, index * 2 + 1);
                    break;

                case PlanTimelineEventKind.UntargetableWindow:
                    // 与上面同一条理由的两端，方向相反（这一段是「打不到」）。必须停在这两端上，否则「20 秒后升空 8 秒」这条声明对推进路径不可见：
                    // 搜索会一路连推几十个 GCD 越过整个窗口，等落到窗口里才发现没有合法动作，而那时「提前把爆发花掉」的可选方案早就被推过去了。
                    at.Offer(scheduled.AtMs, PlanEventKind.EnemyTargetabilityChanged, index * 2);
                    if (PlannerClock.IsKnown(scheduled.EndMs))
                        at.Offer(scheduled.EndMs, PlanEventKind.EnemyTargetabilityChanged, index * 2 + 1);
                    break;

                case PlanTimelineEventKind.ActionLockWindow:
                    // 锁行动也停两端。种类上归到 `PhaseChanged` 是刻意的：锁的来源通常是阶段性的不可行动（过场、被击倒），
                    // `PlanEventKind` 里没有单独的「锁」那一格，补一格要同时动 `PlanEventOrder.KindCount` 与总序，收益只有读数上一个名字。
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

        // 视界边界是派生边界，不是机制事件；`WaitBoundary` 正是「派生事件」那一格，且在总序里排最后——同刻的真实机制事件先结算完。
        if (PlannerClock.IsKnown(horizonMs))
            at.Offer(horizonMs, PlanEventKind.WaitBoundary, 0);
    }

    /// <summary>规则表与结果之间的唯一通道：每一行规则都只调 <see cref="Offer"/>，于是「最早时刻」与「该时刻最早种类」必然出自同一批候选。</summary>
    private ref struct Accumulator
    {
        public long NowMs;
        public long Earliest;
        public long OnlyDueAt;
        public PlanEventKind EarliestKind;
        public int EarliestSourceOrdinal;
        public bool HasEarliestKind;

        public void Offer(long dueAtMs, PlanEventKind kind, int sourceOrdinal)
        {
            // 只认严格未来：零推进不是事件，过去更不是。
            if (!PlannerClock.IsKnown(dueAtMs) || dueAtMs <= NowMs)
                return;

            if (!PlannerClock.IsKnown(Earliest) || dueAtMs < Earliest)
                Earliest = dueAtMs;

            if (!PlannerClock.IsKnown(OnlyDueAt) || dueAtMs != OnlyDueAt)
                return;

            // 内核要报的是这一刻最先结算的那一类；同类的多个来源按来源序号取小。
            if (!HasEarliestKind
                || PlanEventOrder.OrderOf(kind) < PlanEventOrder.OrderOf(EarliestKind)
                || (kind == EarliestKind && sourceOrdinal < EarliestSourceOrdinal))
            {
                EarliestKind = kind;
                EarliestSourceOrdinal = sourceOrdinal;
                HasEarliestKind = true;
            }
        }
    }

}
