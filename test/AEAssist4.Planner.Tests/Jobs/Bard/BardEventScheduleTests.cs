using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 事件表的门：**推进到哪一刻**与**那一刻是什么事件**必须出自同一份规则。
///
/// <para>
/// 这一组测试守的是一个已经发生过的缺陷：时刻算对了，种类恒写成 <see cref="PlanEventKind.GcdReady"/>。
/// 它的症状极轻——状态推进完全正确、收益完全正确、所有既有断言全绿——
/// 但 <see cref="PlanEventOrder"/> 那份"同刻按种类序结算"的总序**在推进路径上没有任何消费者**。
/// 契约里那句话于是只对 <c>PlanEventSettlementTests</c> 成立，对搜索不成立。
/// </para>
/// <para>
/// 所以这里的判据不是"返回了一个键"，而是**返回的键是不是这一刻真的会发生的那一类**。
/// 夹具刻意造成"较早的时刻属于 A 类、较晚的属于 B 类"，让"恒返回某一类"的实现在第一条就红。
/// </para>
/// </summary>
public sealed class BardEventScheduleTests
{
    // 缓冲尺寸只由**测试自己**关心（`CollectAt` 按调用方给的 Span 定容量，内核没有"事件队列容量"这回事）。
    // 曾经借 `PlanCapacity.EventQueue` 取这个数，于是那条常量看起来像生产约定；
    // 它其实只是这几个夹具的长度，写在这里就够了。
    private const int EventBufferCapacity = 16;

    private static BardPlanningKernel MakeKernel(long horizonMs = 120_000) => new(horizonMs);

    /// <summary>
    /// **报的是这一刻真的会发生的种类，而不是恒 <c>GcdReady</c>。**
    ///
    /// <para>
    /// 夹具：GCD 还剩 500，Muse 在 300 到期。最早的一刻是 300，那一刻发生的是"自己的 buff 到期"。
    /// 旧实现会在这里报 <c>GcdReady</c>——一个 300 ms 时根本没发生的事件，
    /// 而它后面所有依赖"这一刻是什么"的逻辑都会跟着串位。
    /// </para>
    /// </summary>
    [Fact]
    public void AdvanceToNextEventReportsTheKindThatActuallyFires()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();
        state.GcdRemainingMs = 500;
        state.SetGauge(PlanGaugeField.MuseRemainingMs, 300, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        state.SetGauge(PlanGaugeField.MuseStacks, 2, PlannerClock.UnknownMs, PlanFactStamp.Applied);

        Assert.True(kernel.AdvanceToNextEvent(state, 120_000, out var next, out var atMs));

        // 最早的一刻是 Muse 到期那一刻，不是 GCD 就绪那一刻。
        Assert.Equal(state.NowMs + 300, atMs.DueAtMs);
        Assert.Equal(atMs.DueAtMs, next.NowMs);

        // 这就是那条判据：必须是"buff 到期"，不能是 GCD 就绪。
        Assert.Equal(PlanEventKind.BuffExpired, atMs.Kind);
        Assert.NotEqual(PlanEventKind.GcdReady, atMs.Kind);

        // 而且那一刻**真的**结算了：Muse 层数与剩余都归零。
        // 只看种类不看效果的话，一个"种类报对但什么都没结算"的实现在这里才会暴露。
        Assert.Equal(0, BardMechanics.GaugeOf(next, PlanGaugeField.MuseRemainingMs));
        Assert.Equal(0, BardMechanics.GaugeOf(next, PlanGaugeField.MuseStacks));

        // GCD 没被误伤：它还剩 200。
        Assert.Equal(200, next.GcdRemainingMs);
    }

    /// <summary>
    /// **同一时刻多类事件，相对序等于 <see cref="PlanEventOrder.KindsInOrder"/>。**
    ///
    /// <para>
    /// 夹具把四类事件全部对到同一毫秒（动画锁结束 / GCD 就绪 / 复唱恢复一层 / buff 到期），
    /// 然后要求清单的先后恰是契约里的相对序。这一条同时钉住两件事：
    /// ① 四类都被认出来了（不是只认出一类）；② 排序问的是 <see cref="PlanEventOrder"/> 而不是自写的次序。
    /// </para>
    /// <para>
    /// 而内核返回的键必须是清单的**首个**——"最先结算的那一类"。若实现挑了别的那个，
    /// 同一毫秒里的结算顺序就从内核这一侧被悄悄改写了，而推演结果不会有任何其它症状。
    /// </para>
    /// </summary>
    [Fact]
    public void AdvanceToNextEventEmitsEveryKindInOrder()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();

        const long at = 1_000;
        state.GcdRemainingMs = at;
        state.AnimationLockRemainingMs = at;
        state.SetGauge(PlanGaugeField.MuseRemainingMs, (int)at, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        state.SetGauge(PlanGaugeField.MuseStacks, 1, PlannerClock.UnknownMs, PlanFactStamp.Applied);

        // 复唱组：掉一层并在同一毫秒恢复，凑出"复唱恢复"这一类。
        var groupIndex = state.IndexOfRecastGroup(BardActionTable.BloodletterRecastGroup);
        Assert.True(groupIndex >= 0, "the kernel start state must carry the bloodletter recast group");
        state.RecastGroups[groupIndex].Charges = 1;
        state.RecastGroups[groupIndex].NextChargeAtMs = state.NowMs + at;

        var buffer = new PlanEventKey[EventBufferCapacity];
        var count = BardEventSchedule.CollectAt(state, state.NowMs + at, 120_000, buffer, out var truncated);

        Assert.False(truncated);
        Assert.True(count >= 4, $"the fixture must produce at least four co-instant events, got {count}");

        var kinds = new PlanEventKind[count];
        for (var index = 0; index < count; index++)
        {
            Assert.Equal(state.NowMs + at, buffer[index].DueAtMs);
            kinds[index] = buffer[index].Kind;
        }

        // 四类都在。
        Assert.Contains(PlanEventKind.AnimationLockEnded, kinds);
        Assert.Contains(PlanEventKind.GcdReady, kinds);
        Assert.Contains(PlanEventKind.ChargeRestored, kinds);
        Assert.Contains(PlanEventKind.BuffExpired, kinds);

        // 相对序 = 契约序。不写成"等于某个硬编码数组"：那样改契约时两处都得改，
        // 而漏改的那一处看起来仍然绿。
        for (var index = 1; index < count; index++)
        {
            Assert.True(
                PlanEventOrder.OrderOf(buffer[index - 1].Kind) <= PlanEventOrder.OrderOf(buffer[index].Kind),
                $"event {index - 1} ({buffer[index - 1].Kind}) must not settle after event {index} ({buffer[index].Kind})");
        }

        // 内核报的是首个。
        Assert.True(kernel.AdvanceToNextEvent(state, 120_000, out var next, out var resolved));
        Assert.Equal(buffer[0].Kind, resolved.Kind);
        Assert.Equal(PlanEventKind.AnimationLockEnded, resolved.Kind);
        Assert.Equal(next.NowMs, resolved.DueAtMs);
    }

    /// <summary>
    /// **没有未来事件 → 返回 false，且状态一字未改。**
    ///
    /// <para>
    /// 零推进不是一个事件：让它返回 true 就是在返回一个"和现在同一时刻"的事件，
    /// 搜索会拿它造出自环，穷举随即无限下沉。这里同时钉住"不推进"与"不改状态"——
    /// 只判前者的话，一个"先改状态再发现推不动"的实现会留下被改坏的状态。
    /// </para>
    /// </summary>
    [Fact]
    public void AdvanceToNextEventRefusesZeroAdvance()
    {
        // ① 已经到达视界：视界、战斗终点、一切到期都在"现在"或更早。
        var kernel = MakeKernel();
        var stuck = kernel.CreateStart();
        stuck.NowMs = 120_000;

        var before = stuck;
        Assert.False(kernel.AdvanceToNextEvent(stuck, 120_000, out var same, out var noKey));
        Assert.Equal(default(PlanEventKey), noKey);
        Assert.Equal(before.NowMs, same.NowMs);
        Assert.Equal(before.Versions, same.Versions);
        Assert.True(before.ValueEquals(in same), "a refused advance must not mutate or return a different state");

        // ② 什么都没有的裸状态：一个到期时刻都读不到。这里最容易出的错是把未知当成 0 排进队列。
        var empty = default(PlannerState);
        Assert.False(kernel.AdvanceToNextEvent(empty, PlannerClock.UnknownMs, out var stillEmpty, out _));
        Assert.Equal(0, stillEmpty.NowMs);

        // ③ 视界正好等于现在：同样不许推进（边界是"到点"，不是"未来"）。
        var atHorizon = kernel.CreateStart();
        atHorizon.NowMs = 5_000;
        atHorizon.CombatEndMs = 5_000;
        Assert.False(kernel.AdvanceToNextEvent(atHorizon, 5_000, out _, out _));
    }

    /// <summary>
    /// **推进不物化成 <see cref="PlanAction.Wait"/>。**
    ///
    /// <para>
    /// 这条是 P0 冻结的硬约束。把"时间跨到下一个机制边界"写成一条等待动作，会让返回的方案里
    /// 含着一内核自己判非法的步骤——在 <see cref="PlanConstraintKind.ActionLock"/> 窗口内连等待都是非法的，
    /// 而"跨到解禁时刻"恰恰是窗口内唯一的出路。于是"最优性已证"与"零硬约束违反"不能同时为真。
    /// </para>
    /// <para>
    /// 判据取两条最硬的：① 推进不改输入状态（它不是 <c>Apply</c>，没有动作被执行）；
    /// ② 由推进产生的 <see cref="PlanStep"/> 里读不出动作——<c>Action</c> 属性直接抛，
    /// 所以它**不可能是** <see cref="PlanActionKind.Wait"/> 或任何别的动作。
    /// </para>
    /// </summary>
    [Fact]
    public void AdvanceDoesNotMaterializeAWaitStep()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();
        state.GcdRemainingMs = 1_200;

        var inputNow = state.NowMs;
        var inputGcd = state.GcdRemainingMs;

        Assert.True(kernel.AdvanceToNextEvent(state, 120_000, out var next, out var atMs));

        // ① 推进是纯的：输入状态没有被就地改动（没有动作被 Apply，也没有隐含的状态变更）。
        Assert.Equal(inputNow, state.NowMs);
        Assert.Equal(inputGcd, state.GcdRemainingMs);
        Assert.NotEqual(inputNow, next.NowMs);

        // ② 推进步骤没有动作可读 —— 它不可能是等待，也不可能是任何别的动作。
        var advanceStep = PlanStep.Advance(atMs.DueAtMs);
        Assert.True(advanceStep.IsAdvance);
        Assert.False(advanceStep.IsAction);
        Assert.Throws<InvalidOperationException>(() => advanceStep.Action);
        Assert.Equal(atMs.DueAtMs, advanceStep.AdvancedToMs);

        // ③ 端到端：把等待额度收到 0，搜索只能靠推进边走动；
        //    产出的方案里凡是推进步，都不携带任何动作（因而不含 Wait）。
        var limited = MakeKernel(30_000);
        var start = limited.CreateStart();
        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];

        var result = PlanOracle.Solve(limited, start, 30_000, new PlanOracleLimits(2, 0, 20_000), candidates);
        Assert.True(result.Steps.Length > 0, "the plan must contain at least one step");

        var advanceCount = 0;
        var lastAdvanceMs = -1L;
        foreach (var step in result.Steps.Span)
        {
            if (!step.IsAdvance)
                continue;

            advanceCount++;
            Assert.Throws<InvalidOperationException>(() => step.Action);
            Assert.True(step.AdvancedToMs > lastAdvanceMs, "advance steps must strictly move forward in time");
            lastAdvanceMs = step.AdvancedToMs;
        }

        Assert.True(advanceCount > 0, "with zero wait allowance the search must reach the horizon through advance steps");
    }

    /// <summary>
    /// **时间轴事件进事件表。**
    ///
    /// <para>
    /// 这条守的是一个非常安静的结构缺口：`PlannerState.TimelineEvents` 在此之前
    /// 全仓**零生产写入者、零消费者**。世界把已宣布的伤害/击退/区间/阶段填进状态，
    /// 推进路径却只读状态自带的计时器 ⇒ 事件表再密也不改变任何一次推进，
    /// 而所有既有断言依然全绿（它们测的是"状态自带的计时器"）。
    /// </para>
    /// <para>
    /// 夹具刻意让 GCD 落在时间轴事件**之后**：一个"只读状态计时器"的实现在这里会报
    /// <c>GcdReady</c>@5000，而正确答案是 <c>DamageTaken</c>@700。
    /// </para>
    /// </summary>
    [Fact]
    public void ATimelineEventBecomesAnEventTheSchedulerReports()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();
        state.GcdRemainingMs = 5_000;

        state.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.Damage,
            AtMs = 700,
            Stamp = PlanFactStamp.Observed
        };
        state.TimelineEventCount = 1;

        Assert.True(kernel.AdvanceToNextEvent(state, 120_000, out var next, out var atMs));

        // 最早的一刻是时间轴宣布的那一下，不是 GCD 就绪。
        Assert.Equal(700, atMs.DueAtMs);
        Assert.Equal(PlanEventKind.DamageTaken, atMs.Kind);
        Assert.NotEqual(PlanEventKind.GcdReady, atMs.Kind);
        Assert.Equal(700, next.NowMs);
    }

    /// <summary>
    /// **可攻击区间报两端。**
    ///
    /// <para>
    /// 只报开启端的话，推进路径永远不会停在窗口关闭那一刻，于是"这段时间打不了"
    /// 只在窗口开头成立一次、之后照打不误——而那是**最坏的一种错**：它让一个更严格的
    /// 环境读起来像一个更宽松的环境。
    /// </para>
    /// </summary>
    [Fact]
    public void ATargetableWindowReportsBothEnds()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();
        state.GcdRemainingMs = 9_000;

        state.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.TargetableWindow,
            AtMs = 1_000,
            EndMs = 2_000,
            Stamp = PlanFactStamp.Observed
        };
        state.TimelineEventCount = 1;

        // 第一站：开窗。
        Assert.True(kernel.AdvanceToNextEvent(state, 120_000, out var atOpen, out var openKey));
        Assert.Equal(1_000, openKey.DueAtMs);
        Assert.Equal(PlanEventKind.EnemyTargetabilityChanged, openKey.Kind);

        // 第二站：关窗——同一类，但时刻不同。只报开端的实现会直接跳到 GCD@9000 之后。
        Assert.True(kernel.AdvanceToNextEvent(atOpen, 120_000, out var atClose, out var closeKey));
        Assert.Equal(2_000, closeKey.DueAtMs);
        Assert.Equal(PlanEventKind.EnemyTargetabilityChanged, closeKey.Kind);
        Assert.Equal(2_000, atClose.NowMs);
    }

    /// <summary>
    /// **同类事件不同种类不塌成一类**：击退与阶段切换各有自己的格子。
    ///
    /// <para>
    /// 三格是这一次补齐的（<see cref="PlanEventKind.DamageTaken"/>、
    /// <see cref="PlanEventKind.Knockback"/>、<see cref="PlanEventKind.PhaseChanged"/>）。
    /// 都塞进某一格的话，这件事在读数上完全看不出来——事件确实被报出来了，
    /// 只是报成了一个错误的种类，而种类决定同刻次序。
    /// </para>
    /// </summary>
    [Fact]
    public void KnockbackAndPhaseChangeKeepTheirOwnKinds()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();
        state.GcdRemainingMs = 9_000;

        state.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.Knockback,
            AtMs = 400,
            Stamp = PlanFactStamp.Observed
        };
        state.TimelineEvents[1] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.PhaseChange,
            AtMs = 800,
            Stamp = PlanFactStamp.Observed
        };
        state.TimelineEventCount = 2;

        Assert.True(kernel.AdvanceToNextEvent(state, 120_000, out var afterKnockback, out var knockbackKey));
        Assert.Equal(400, knockbackKey.DueAtMs);
        Assert.Equal(PlanEventKind.Knockback, knockbackKey.Kind);

        Assert.True(kernel.AdvanceToNextEvent(afterKnockback, 120_000, out _, out var phaseKey));
        Assert.Equal(800, phaseKey.DueAtMs);
        Assert.Equal(PlanEventKind.PhaseChanged, phaseKey.Kind);
    }

    /// <summary>
    /// **已经过去的时间轴事件不是事件。**
    ///
    /// <para>
    /// 内核的推进只认严格未来（"原地不动不是事件"）。时间轴里留着一条已经发生的记录
    /// ——那是观测的正常形态，不是缺陷——但它绝不能让推进停在现在或倒退。
    /// 与 <see cref="AdvanceToNextEventRefusesZeroAdvance"/> 是同一条规矩的时间轴版本：
    /// 那条守的是"零推进"，这条守的是"过去更不行"。
    /// </para>
    /// </summary>
    [Fact]
    public void ATimelineEventInThePastIsNotAnEvent()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();
        state.NowMs = 1_000;
        state.GcdRemainingMs = 3_000;

        state.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.Damage,
            AtMs = 500,
            Stamp = PlanFactStamp.Observed
        };
        state.TimelineEventCount = 1;

        Assert.True(kernel.AdvanceToNextEvent(state, 120_000, out var next, out var atMs));

        // 停的是 GCD，不是那条已经过去的伤害。
        Assert.Equal(4_000, atMs.DueAtMs);
        Assert.Equal(PlanEventKind.GcdReady, atMs.Kind);
        Assert.Equal(4_000, next.NowMs);
    }

    /// <summary>
    /// **已声明的可攻击区间比槽位读数更窄时，以区间为准。**
    ///
    /// <para>
    /// 这条守的是"事件被报出来"与"事件影响决策"之间的那道缝。仅把区间送进事件表只能让
    /// 推进停在窗口两端（<see cref="ATargetableWindowReportsBothEnds"/> 已守那一半）；
    /// 如果没有任何判定去读它，那么"这两个 GCD 里它打不了"这件事在搜索里**完全不存在**——
    /// 区间成了一个只有读数意义的装饰。
    /// </para>
    /// <para>
    /// 三组判据：① 区间外的一发必须非法（否则区间无效）；② 区间内必须合法
    /// （否则判据把整个域关死了）；③ 时间轴什么都没说时必须合法
    /// （否则所有没有时间轴的状态变成零合法动作，那是把缺陷换成另一个缺陷）。
    /// </para>
    /// </summary>
    [Fact]
    public void ADeclaredTargetableWindowGatesHostileActions()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();
        state.GcdRemainingMs = 0;
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));

        var enemy = state.Enemies[0].Identity;
        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, candidates, out _);

        // 先找一发带敌对目标的动作当判据载体（没有它，这一条测试什么也证明不了）。
        PlanAction hostile = default;
        var found = false;
        for (var index = 0; index < count; index++)
        {
            if (!candidates[index].Target.IsEnemy)
                continue;
            hostile = candidates[index];
            found = true;
            break;
        }

        Assert.True(found, "the fixture must offer at least one hostile-target action");

        // ③ 基线：时间轴什么都没说 ⇒ 合法。
        Assert.True(kernel.IsLegal(state, hostile, out var baselineReason), baselineReason);

        // ① 声明一个 [5_000, 6_000) 的窗口，而现在（0）在窗口外 ⇒ 非法。
        var outside = state.Clone();
        outside.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.TargetableWindow,
            AtMs = 5_000,
            EndMs = 6_000,
            Stamp = PlanFactStamp.Observed
        };
        outside.TimelineEventCount = 1;
        Assert.False(kernel.IsLegal(outside, hostile, out var outsideReason));
        Assert.Contains("targetable window", outsideReason);

        // ② 把现在挪进窗口 ⇒ 又合法（窗口是"允许"，不是"禁止"）。
        var inside = outside.Clone();
        inside.NowMs = 5_500;
        Assert.True(kernel.IsLegal(inside, hostile, out var insideReason), insideReason);

        // 半开区间：终点那一刻已经不在窗口里。
        var atEnd = outside.Clone();
        atEnd.NowMs = 6_000;
        Assert.False(kernel.IsLegal(atEnd, hostile, out _));
    }

    /// <summary>
    /// **估计出来的窗口不参与硬判定。**
    ///
    /// <para>
    /// 与 <see cref="PlanEnemySlot.IsActionable"/> 同一条规矩：估计值可以拿来排序候选，
    /// 但不能进硬可行性——用一个猜测去证明"这一发打不到"，就是把猜测当成了证据。
    /// </para>
    /// </summary>
    [Fact]
    public void AnEstimatedTargetableWindowDoesNotGateActions()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();
        state.GcdRemainingMs = 0;
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));

        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, candidates, out _);

        PlanAction hostile = default;
        var found = false;
        for (var index = 0; index < count; index++)
        {
            if (!candidates[index].Target.IsEnemy)
                continue;
            hostile = candidates[index];
            found = true;
            break;
        }

        Assert.True(found, "the fixture must offer at least one hostile-target action");

        var state1 = state.Clone();
        state1.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.TargetableWindow,
            AtMs = 5_000,
            EndMs = 6_000,
            Stamp = PlanFactStamp.Estimated
        };
        state1.TimelineEventCount = 1;

        Assert.True(kernel.IsLegal(state1, hostile, out var reason), reason);

        // 而同一个窗口换成可靠戳，判定就要生效——否则上面那条"合法"什么也没证明。
        var reliable = state1.Clone();
        reliable.TimelineEvents[0].Stamp = PlanFactStamp.Observed;
        Assert.False(kernel.IsLegal(reliable, hostile, out _));
    }

    /// <summary>
    /// **缓冲不够时丢掉的是总序尾部，不是"最后被走到"的那几条。**
    ///
    /// <para>
    /// 这条保证曾经是假的，而且假得没有症状：文档写着"先排序后截断"，代码却先按
    /// <c>Walk</c> 的顺序填满再排序，于是被丢的是最后走到的键。诊断清单因此在缓冲不足时
    /// **丢掉最早那个事件**——清单看起来仍然有序、条数也对，只是最早的没了。
    /// </para>
    /// <para>
    /// 夹具刻意让"总序最小"的那个键**最后才被走到**：<c>CombatTerminal</c> 的结算序是 0
    /// （最先），但它在 <c>Walk</c> 里排在 <c>GcdReady</c>（序 5）之后。缓冲只留一个位置时，
    /// 旧实现留下 <c>GcdReady</c>，新实现必须留下 <c>CombatTerminal</c>。
    /// </para>
    /// </summary>
    [Fact]
    public void CollectAtDropsTheTailRatherThanTheEarliestKey()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();

        const long at = 1_000;
        state.GcdRemainingMs = at;                  // GcdReady，结算序 5，先被走到
        state.CombatEndMs = state.NowMs + at;       // CombatTerminal，结算序 0，后被走到

        var buffer = new PlanEventKey[1];
        var count = BardEventSchedule.CollectAt(state, state.NowMs + at, 120_000, buffer, out var truncated);

        Assert.True(truncated, "a one-slot buffer cannot hold two co-instant events");
        Assert.Equal(1, count);

        // 留下来的必须是**总序最小**那个，而不是最先被走到那个。
        Assert.Equal(PlanEventKind.CombatTerminal, buffer[0].Kind);

        // 与"缓冲够大时的首个"对齐：两条路径对"哪个键排在前面"必须给同一个答案，
        // 否则"截断只丢尾部"这句话就只是截断路径上的局部说法。
        var roomy = new PlanEventKey[EventBufferCapacity];
        var roomyCount = BardEventSchedule.CollectAt(state, state.NowMs + at, 120_000, roomy, out var roomyTruncated);
        Assert.False(roomyTruncated);
        Assert.True(roomyCount >= 2, $"the fixture must offer at least two co-instant events, got {roomyCount}");
        Assert.Equal(roomy[0].Kind, buffer[0].Kind);
    }

    /// <summary>
    /// **没给出可用终点的可攻击区间按"从那一刻起一直开着"读，而不是"立刻关"。**
    ///
    /// <para>
    /// <c>PlanTimelineEvent.EndMs</c> 的默认值是 <c>0</c>，而 <c>PlannerClock.IsKnown(0)</c> 为真。
    /// 于是"忘了填 <c>EndMs</c>"会被读成"窗口在 0 处就关了"，从那一刻起**所有敌对动作永久非法**，
    /// 且没有任何报错——症状是"方案里一发敌对动作都没有"，根因却在另一个字段上。
    /// <c>EndMs &lt; AtMs</c> 同理：按字面它不含任何时刻，却仍会把"有声明"立起来。
    /// </para>
    /// <para>
    /// 判据分两支且必须同时成立：缺省 <c>EndMs</c> 时窗口**开着**（动作合法），
    /// 而写对了终点时窗口仍然**关得上**（区间外仍非法）——只测前一半的话，
    /// 一个"永远返回合法"的实现也能通过。
    /// </para>
    /// </summary>
    [Fact]
    public void AWindowWithoutAUsableEndStaysOpenInsteadOfClosingAtZero()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();
        state.GcdRemainingMs = 0;
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));

        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, candidates, out _);

        PlanAction hostile = default;
        var found = false;
        for (var index = 0; index < count; index++)
        {
            if (!candidates[index].Target.IsEnemy)
                continue;
            hostile = candidates[index];
            found = true;
            break;
        }

        Assert.True(found, "the fixture must offer at least one hostile-target action");

        // ① 忘了填 EndMs（默认 0）⇒ 窗口从 AtMs 起一直开着。
        var missingEnd = state.Clone();
        missingEnd.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.TargetableWindow,
            AtMs = 0,
            Stamp = PlanFactStamp.Observed
        };
        missingEnd.TimelineEventCount = 1;
        Assert.True(kernel.IsLegal(missingEnd, hostile, out var missingReason), missingReason);

        // ② EndMs 早于 AtMs（畸形但不该把整条声明变成"永久禁止"）。
        var inverted = state.Clone();
        inverted.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.TargetableWindow,
            AtMs = 5_000,
            EndMs = 1_000,
            Stamp = PlanFactStamp.Observed
        };
        inverted.TimelineEventCount = 1;

        var beforeStart = inverted.Clone();
        beforeStart.NowMs = 0;
        Assert.False(kernel.IsLegal(beforeStart, hostile, out _));   // 还没开

        var afterStart = inverted.Clone();
        afterStart.NowMs = 6_000;
        Assert.True(kernel.IsLegal(afterStart, hostile, out var afterReason), afterReason); // 假设一直开着

        // ③ 写对了终点时窗口仍然关得上——否则前两条只是证明了"永不阻止"。
        var wellFormed = state.Clone();
        wellFormed.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = PlanTimelineEventKind.TargetableWindow,
            AtMs = 5_000,
            EndMs = 6_000,
            Stamp = PlanFactStamp.Observed
        };
        wellFormed.TimelineEventCount = 1;

        var outside = wellFormed.Clone();
        outside.NowMs = 7_000;
        Assert.False(kernel.IsLegal(outside, hostile, out _));
    }

    /// <summary>
    /// **给一只敌人声明的窗口不挡另一只。**
    ///
    /// <para>
    /// <c>PlanTimelineEvent.Subject</c> 的文档把它定义成"这条事件对谁生效"，
    /// 只有 <c>PlanTargetId.None</c> 才是环境级。两只敌人时"A 现在无敌"与"B 现在能打"
    /// 完全可以同时成立。若判定只按时刻不看主体，给 A 声明的窗口会把打 B 的动作也挡掉——
    /// 那是**多挡**，比少挡更难发现：读数上"窗口正在生效"，实际后果是整段时间里两只都打不了。
    /// </para>
    /// <para>
    /// 判据必须双向：把主体换成 B 之后，被挡的必须换成 B。只测"给 A 的窗口挡 A"的话，
    /// 一个完全忽略 <c>Subject</c>（谁都不看）的实现同样通过。
    /// </para>
    /// </summary>
    [Fact]
    public void AWindowDeclaredForOneEnemyDoesNotGateAnother()
    {
        var kernel = MakeKernel();
        var state = kernel.CreateStart();
        state.GcdRemainingMs = 0;
        var first = PlanTargetId.For(7UL, 1);
        var second = PlanTargetId.For(8UL, 2);
        BardPlanningKernel.AddTarget(ref state, first);
        BardPlanningKernel.AddTarget(ref state, second);

        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, candidates, out _);

        PlanAction againstFirst = default;
        PlanAction againstSecond = default;
        var foundFirst = false;
        var foundSecond = false;
        for (var index = 0; index < count; index++)
        {
            if (!candidates[index].Target.IsEnemy)
                continue;
            var target = candidates[index].Target.Enemy;
            if (!foundFirst && target.Equals(first))
            {
                againstFirst = candidates[index];
                foundFirst = true;
            }
            else if (!foundSecond && target.Equals(second))
            {
                againstSecond = candidates[index];
                foundSecond = true;
            }
        }

        Assert.True(foundFirst, "the fixture must offer a hostile action against the first enemy");
        Assert.True(foundSecond, "the fixture must offer a hostile action against the second enemy");

        // 窗口 [5_000, 10_000) 只声明给第一只——它**不含现在（0）**，所以对第一只就是"挡住"。
        PlannerState WithWindow(PlanTargetId subject)
        {
            var windowed = state.Clone();
            windowed.TimelineEvents[0] = new PlanTimelineEvent
            {
                Kind = PlanTimelineEventKind.TargetableWindow,
                AtMs = 5_000,
                EndMs = 10_000,
                Subject = subject,
                Stamp = PlanFactStamp.Observed
            };
            windowed.TimelineEventCount = 1;
            return windowed;
        }

        var onFirst = WithWindow(first);
        Assert.False(kernel.IsLegal(onFirst, againstFirst, out var blockedReason));
        Assert.Contains("targetable window", blockedReason);
        Assert.True(kernel.IsLegal(onFirst, againstSecond, out var freeReason), freeReason);

        // 反向：把主体换成第二只，被挡的必须换成第二只。
        var onSecond = WithWindow(second);
        Assert.True(kernel.IsLegal(onSecond, againstFirst, out var freeAgain), freeAgain);
        Assert.False(kernel.IsLegal(onSecond, againstSecond, out _));

        // 环境级（None）声明才挡所有目标。
        var environmental = WithWindow(PlanTargetId.None);
        Assert.False(kernel.IsLegal(environmental, againstFirst, out _));
        Assert.False(kernel.IsLegal(environmental, againstSecond, out _));
    }
}
