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

        var buffer = new PlanEventKey[PlanCapacity.EventQueue];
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
}
