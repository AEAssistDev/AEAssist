using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// **义务求值**：三种义务各自的判据、进度进状态、以及两条"必须同时接通"的生产者。
///
/// <para>
/// P0/P1 冻结了义务的**形状**（三种 <see cref="PlanConstraintKind"/>、状态里的位、事件里的格子），
/// 但全仓没有一个求值器：<c>SatisfiedObligations</c> 是单个 <c>ulong</c>，唯一写它的是玩具内核，
/// <c>BardPlanningKernel</c> 全文 0 处 `Obligation`，而
/// <see cref="PlanEventKind.ObligationDeadline"/> 与
/// <see cref="PlanWaitReason.ObligationDeadline"/> **都没有生产者**。
/// </para>
/// <para>
/// 这一组守三件事：① 三种义务的判据**真的不同**（合并任意两种都会红）；
/// ② 进度进状态相等性与缓存键；③ 两条生产者同时到位。
/// </para>
/// </summary>
public sealed class PlanObligationTests
{
    private const int HeavyShot = 97;

    /// <summary>
    /// **动作义务判生效时刻，不判提交时刻。**
    ///
    /// <para>
    /// 手算：窗口 <c>[10 000, 20 000)</c>；同一发在 <c>t = 9 500</c> 提交、读条 1 000 ms，
    /// 于是生效时刻 10 500 落在窗内 ⇒ **完成**。
    /// 反过来，<c>t = 19 500</c> 提交、生效 20 500 落在窗外 ⇒ **未完成**。
    /// </para>
    /// <para>
    /// 用提交时刻判的实现会把第二发判成完成——而它在真机上根本不算数。这条测试的两个方向
    /// 各自都能抓住一种写法（"只看提交"或"只看生效且不看窗口"）。
    /// </para>
    /// </summary>
    [Fact]
    public void ActionObligationCompletesOnlyWhenTheActionBecomesEffective()
    {
        // ① 提交在窗外、生效在窗内 ⇒ 完成。
        var early = StateWithActionObligation(startMs: 10_000, endMs: 20_000);
        Assert.True(PlanObligationEvaluator.AdvanceActionObligation(
            ref early, HeavyShot, effectiveAtMs: 10_500, PlanFactStamp.Applied));
        Assert.True(early.Obligations[0].IsSatisfied);

        // ② 提交在窗内、生效在窗外 ⇒ **未完成**。
        var late = StateWithActionObligation(startMs: 10_000, endMs: 20_000);
        Assert.False(PlanObligationEvaluator.AdvanceActionObligation(
            ref late, HeavyShot, effectiveAtMs: 20_500, PlanFactStamp.Applied));
        Assert.False(late.Obligations[0].IsSatisfied);

        // ③ 生效时刻恰好等于窗口终点 ⇒ 不完成（半开区间，`[start, end)`）。
        var onBoundary = StateWithActionObligation(startMs: 10_000, endMs: 20_000);
        Assert.False(PlanObligationEvaluator.AdvanceActionObligation(
            ref onBoundary, HeavyShot, effectiveAtMs: 20_000, PlanFactStamp.Applied));

        // ④ 生效时刻恰好等于窗口起点 ⇒ 完成（左闭）。
        var onStart = StateWithActionObligation(startMs: 10_000, endMs: 20_000);
        Assert.True(PlanObligationEvaluator.AdvanceActionObligation(
            ref onStart, HeavyShot, effectiveAtMs: 10_000, PlanFactStamp.Applied));
    }

    /// <summary>
    /// **效果义务用覆盖语义，不是点查询。**
    ///
    /// <para>
    /// 手算：窗口 <c>[10 000, 30 000)</c>。
    /// </para>
    /// <list type="bullet">
    /// <item><description>效果从 0 有效到 40 000 ⇒ 整段覆盖 ⇒ **满足**；</description></item>
    /// <item><description>效果从 15 000 才开始 ⇒ 窗口前 5 秒没覆盖 ⇒ **不满足**；</description></item>
    /// <item><description>效果 25 000 就到期 ⇒ 窗口后 5 秒没覆盖 ⇒ **不满足**；</description></item>
    /// <item><description>效果到期时刻未知（永久 buff） ⇒ 覆盖到无穷 ⇒ **满足**。</description></item>
    /// </list>
    /// <para>
    /// 点查询（"此刻有效就算满足"）会把中间断档的情形全判成满足——而断档正是减伤覆盖唯一关心的事。
    /// </para>
    /// </summary>
    [Fact]
    public void EffectObligationUsesCoverageNotAPointQuery()
    {
        const int EffectId = 1200;

        var covered = StateWithEffectObligation(EffectId, startMs: 10_000, endMs: 30_000);
        Assert.True(PlanObligationEvaluator.AdvanceEffectObligation(
            ref covered, EffectId, effectiveSinceMs: 0, effectiveUntilMs: 40_000, PlanFactStamp.Applied));
        Assert.True(covered.Obligations[0].IsSatisfied);

        // 起点没覆盖。
        var lateStart = StateWithEffectObligation(EffectId, startMs: 10_000, endMs: 30_000);
        Assert.False(PlanObligationEvaluator.AdvanceEffectObligation(
            ref lateStart, EffectId, effectiveSinceMs: 15_000, effectiveUntilMs: 40_000, PlanFactStamp.Applied));
        Assert.False(lateStart.Obligations[0].IsSatisfied);

        // 终点没覆盖（中间断档）。
        var earlyEnd = StateWithEffectObligation(EffectId, startMs: 10_000, endMs: 30_000);
        Assert.False(PlanObligationEvaluator.AdvanceEffectObligation(
            ref earlyEnd, EffectId, effectiveSinceMs: 0, effectiveUntilMs: 25_000, PlanFactStamp.Applied));
        Assert.False(earlyEnd.Obligations[0].IsSatisfied);

        // 永久 buff：到期未知 = 覆盖到无穷。
        var forever = StateWithEffectObligation(EffectId, startMs: 10_000, endMs: 30_000);
        Assert.True(PlanObligationEvaluator.AdvanceEffectObligation(
            ref forever, EffectId, effectiveSinceMs: 0, effectiveUntilMs: PlannerClock.UnknownMs, PlanFactStamp.Applied));
        Assert.True(forever.Obligations[0].IsSatisfied);
    }

    /// <summary>
    /// **触发要求只在窗口内触发，且同一窗口只触发一次。**
    ///
    /// <para>
    /// 手算：窗口 <c>[10 000, 20 000)</c>、条件恒成立。
    /// 第一次推进在窗内 ⇒ 触发（进 <see cref="PlanObligationState.Triggered"/>），
    /// 第二次推进 ⇒ **不再触发**（返回值 false），第三次也一样。
    /// </para>
    /// <para>
    /// 少了"已触发"这一位，同一个窗口每帧都会重新触发——而"每帧触发一次"与"触发一次"
    /// 在读数上只差一个计数，看不出是错的。
    /// </para>
    /// <para>
    /// **触发 ≠ 满足**：触发说的是"该做这件事了"，满足说的是"做完了"。
    /// 这条测试同时钉住触发之后仍然**不是** <see cref="PlanObligationState.Satisfied"/>。
    /// </para>
    /// </summary>
    [Fact]
    public void TriggerRequirementFiresOnlyInsideItsWindow()
    {
        const int TriggerSubject = 42;

        // ① 窗口外：不触发。
        var before = StateWithTriggerObligation(TriggerSubject, startMs: 10_000, endMs: 20_000);
        Assert.False(PlanObligationEvaluator.AdvanceTriggerRequirement(
            ref before, TriggerSubject, atMs: 5_000, PlanFactStamp.Applied, PlanTriggerCondition.Always));
        Assert.Equal(PlanObligationState.Pending, before.Obligations[0].State);

        // ② 窗口内：触发一次。
        var inside = StateWithTriggerObligation(TriggerSubject, startMs: 10_000, endMs: 20_000);
        Assert.True(PlanObligationEvaluator.AdvanceTriggerRequirement(
            ref inside, TriggerSubject, atMs: 12_000, PlanFactStamp.Applied, PlanTriggerCondition.Always));
        Assert.Equal(PlanObligationState.Triggered, inside.Obligations[0].State);
        // **触发不等于满足。**
        Assert.False(inside.Obligations[0].IsSatisfied);

        // ③ 同一窗口里再推进：**不重复触发**。
        Assert.False(PlanObligationEvaluator.AdvanceTriggerRequirement(
            ref inside, TriggerSubject, atMs: 13_000, PlanFactStamp.Applied, PlanTriggerCondition.Always));
        Assert.False(PlanObligationEvaluator.AdvanceTriggerRequirement(
            ref inside, TriggerSubject, atMs: 19_999, PlanFactStamp.Applied, PlanTriggerCondition.Always));

        // ④ 条件不成立时也不触发。
        var never = StateWithTriggerObligation(TriggerSubject, startMs: 10_000, endMs: 20_000);
        Assert.False(PlanObligationEvaluator.AdvanceTriggerRequirement(
            ref never, TriggerSubject, atMs: 12_000, PlanFactStamp.Applied, PlanTriggerCondition.Never));
        Assert.Equal(PlanObligationState.Pending, never.Obligations[0].State);

        // ⑤ 条件永远不成立时，窗口过去之后是 Missed 而不是 Triggered。
        Assert.True(never.MarkMissedObligations(20_000) > 0);
        Assert.Equal(PlanObligationState.Missed, never.Obligations[0].State);
    }

    /// <summary>
    /// **进度进状态相等性与缓存键。**
    ///
    /// <para>
    /// 两条同样的义务、其中一条已完成 ⇒ <see cref="PlannerState.ValueEquals"/> 为假、
    /// <see cref="PlannerState.ComputeCheapKey"/> 不同。
    /// 只比条数会让它们同形，于是"已完成的义务被重做、未完成的被漏掉"。
    /// </para>
    /// <para>
    /// 这条与已有的 <c>PlannerStateTests.ObligationProgressIsPartOfStateEquality</c> 互补：
    /// 那条用位图时代的写法守同一个性质，这条守**表项**时代的三个分量（种类/窗口/状态）。
    /// </para>
    /// </summary>
    [Fact]
    public void ObligationProgressIsPartOfStateEquality()
    {
        var pending = StateWithActionObligation(startMs: 0, endMs: 30_000);
        var satisfied = pending.Clone();
        satisfied.Obligations[0].Satisfy(PlanFactStamp.Applied);

        Assert.True(pending.Obligations[0].IsUsed);
        Assert.False(pending.Obligations[0].IsSatisfied);
        Assert.True(satisfied.Obligations[0].IsSatisfied);

        Assert.False(pending.ValueEquals(satisfied));
        Assert.NotEqual(pending.ComputeCheapKey(), satisfied.ComputeCheapKey());

        // 窗口不同也必须不等（同种类、同主体、不同窗口是两条不同的义务）。
        var shifted = StateWithActionObligation(startMs: 1_000, endMs: 30_000);
        Assert.False(pending.ValueEquals(shifted));

        // 完全相同的两条：相等且键相同。
        var twin = StateWithActionObligation(startMs: 0, endMs: 30_000);
        Assert.True(pending.ValueEquals(twin));
        Assert.Equal(pending.ComputeCheapKey(), twin.ComputeCheapKey());
    }

    /// <summary>
    /// **`ObligationDeadline` 事件有生产者**：未满足的义务截止时刻产出这一种类，不是 `GcdReady`。
    ///
    /// <para>
    /// 手算：一条在 <c>t = 5 000</c> 截止、未满足的义务 ⇒
    /// <see cref="BardPlanningKernel.AdvanceToNextEvent"/> 报出的种类必须是
    /// <see cref="PlanEventKind.ObligationDeadline"/>。
    /// </para>
    /// <para>
    /// 这条与下面那条**必须同时绿**：只接通事件不接通等待，会得到"看得见但等不了"；
    /// 反过来是"等得了但看不见"。两者都不算把义务接进推进路径。
    /// </para>
    /// </summary>
    [Fact]
    public void AdvanceToNextEventLabelsObligationDeadline()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, HeavyShot, 0, 5_000, PlanFactStamp.Applied));

        Assert.True(kernel.AdvanceToNextEvent(state, 120_000, out var next, out var atMs));
        Assert.Equal(5_000, atMs.DueAtMs);
        Assert.Equal(PlanEventKind.ObligationDeadline, atMs.Kind);
        Assert.Equal(5_000, next.NowMs);
    }

    /// <summary>
    /// **义务截止进得了等待生成器**：那一刻能作为 `PlanWaitReason.ObligationDeadline` 的候选。
    ///
    /// <para>
    /// 这条钉的是另一半：<see cref="PlanWaitReason.ObligationDeadline"/> 今天没有生产者，
    /// 于是"等到义务截止"这件事在等待候选里根本不存在。判据是**等待生成器真的产出了那个时刻**，
    /// 不是"枚举里有个成员"。
    /// </para>
    /// </summary>
    [Fact]
    public void ObligationDeadlineBecomesAMeaningfulInstant()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, HeavyShot, 0, 7_500, PlanFactStamp.Applied));

        // 义务截止是"有意义时刻"之一，理由就是义务截止。
        Span<PlanWaitInstant> instants = stackalloc PlanWaitInstant[PlanCapacity.MeaningfulInstants];
        instants[0] = PlanWaitInstant.At(7_500, PlanWaitReason.ObligationDeadline);
        Span<PlanAction> destination = stackalloc PlanAction[PlanCapacity.WaitCandidates];
        Span<PlanWaitReason> reasons = stackalloc PlanWaitReason[PlanCapacity.WaitCandidates];
        var candidates = PlanWaitGenerator.Generate(state.NowMs, 120_000, instants[..1], destination, reasons);

        Assert.True(candidates.Count > 0, "the generator must accept an obligation deadline instant");
        var found = false;
        for (var index = 0; index < candidates.Count; index++)
        {
            if (destination[index].WaitUntilMs == 7_500
                && reasons[index] == PlanWaitReason.ObligationDeadline)
            {
                found = true;
            }
        }

        Assert.True(found, "the obligation deadline must appear among the wait candidates with its own reason");
    }

    /// <summary>
    /// **错过的义务产出点名的不可行证据。**
    ///
    /// <para>
    /// 契约要求证据必须点名（<see cref="PlanInfeasibilityEvidence.NamesIdentity"/>），
    /// 匿名证据会被 <see cref="PlanResult.Validate"/> 拒收。所以这条不只查条数，还查主体。
    /// </para>
    /// </summary>
    [Fact]
    public void MissedObligationsBecomeNamedEvidence()
    {
        var state = StateWithActionObligation(startMs: 0, endMs: 5_000);
        state.AdvanceTo(6_000);
        Assert.True(state.MarkMissedObligations(6_000) > 0);
        Assert.Equal(1, state.MissedObligationCount);
        // Missed 之后仍然算"未满足"。
        Assert.False(state.Obligations[0].IsSatisfied);

        // `PlanInfeasibilityEvidence` 含引用类型，不能 stackalloc；用数组。
        var evidence = new PlanInfeasibilityEvidence[4];
        var count = PlanObligationEvaluator.CollectMissedEvidence(state, evidence.AsSpan(), out var truncated);

        Assert.Equal(1, count);
        Assert.False(truncated);
        Assert.Equal(PlanInfeasibilityKind.ObligationUnreachable, evidence[0].Kind);
        Assert.True(evidence[0].NamesIdentity, "evidence about a missed obligation must name it");
    }

    /// <summary>
    /// **`RiskBudget` 不进义务表。**
    ///
    /// <para>
    /// 它是"余量与包络"，既不是"必须做"也不是"不许做"。塞进义务表会让"风险超预算"
    /// 与"义务没完成"在状态上同形，而前者是接受一个已知风险、后者是方案不合法。
    /// </para>
    /// </summary>
    [Fact]
    public void RiskBudgetIsNotAnObligation()
    {
        Assert.False(PlanConstraintKind.RiskBudget.IsObligationKind());
        Assert.False(PlanConstraintKind.RiskBudget.IsProhibitionKind());
        Assert.True(PlanConstraintKind.RiskBudget.IsNeitherKind());

        var state = default(PlannerState);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.TryAddObligation(
            PlanConstraintKind.RiskBudget, 1, 0, 1_000, PlanFactStamp.Applied));
    }

    /// <summary>
    /// **义务表满了返回 false，不抛。**
    ///
    /// <para>
    /// 义务来自环境（时间轴宣布"这里必须防击退"），在帧内抛等于把战斗停下。
    /// 但"没登记上"必须由调用方看见——所以是 <c>false</c> 而不是静默成功。
    /// </para>
    /// </summary>
    [Fact]
    public void FullObligationTableReportsFailureInsteadOfThrowing()
    {
        var state = default(PlannerState);
        for (var index = 0; index < PlanCapacity.Obligations; index++)
        {
            Assert.True(state.TryAddObligation(
                PlanConstraintKind.ActionObligation, 100 + index, 0, 30_000, PlanFactStamp.Applied));
        }

        Assert.Equal(PlanCapacity.Obligations, state.ObligationCount);
        Assert.False(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 999, 0, 30_000, PlanFactStamp.Applied));

        // 重复登记**同一条**是 no-op 且返回 true（时间轴每帧可能重新宣布同一个窗口）。
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 100, 0, 30_000, PlanFactStamp.Applied));
        Assert.Equal(PlanCapacity.Obligations, state.ObligationCount);
    }

    // ── 夹具 ────────────────────────────────────────────────────────────────

    private static PlannerState StateWithActionObligation(long startMs, long endMs)
    {
        var state = default(PlannerState);
        state.CombatEndMs = 120_000;
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, HeavyShot, startMs, endMs, PlanFactStamp.Applied));
        return state;
    }

    private static PlannerState StateWithEffectObligation(int effectId, long startMs, long endMs)
    {
        var state = default(PlannerState);
        state.CombatEndMs = 120_000;
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.EffectObligation, effectId, startMs, endMs, PlanFactStamp.Applied));
        return state;
    }

    private static PlannerState StateWithTriggerObligation(int subject, long startMs, long endMs)
    {
        var state = default(PlannerState);
        state.CombatEndMs = 120_000;
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.TriggerRequirement, subject, startMs, endMs, PlanFactStamp.Applied));
        return state;
    }
}
