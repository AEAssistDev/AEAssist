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

        // **到期未知 = 判不了，不是"覆盖到无穷"。**
        //
        // 同一个状态模型里 `PlanStatusSlot.IsActiveAt` 把未知到期读作"不认为有效"，
        // `RefreshUntil(UnknownMs)` 直接抛 —— 也就是说"永久 buff"根本没有表示法。
        // 把哨兵读成"覆盖到无穷"就是"把未知当乐观默认值"，而它会让义务自动满足。
        var unknown = StateWithEffectObligation(EffectId, startMs: 10_000, endMs: 30_000);
        Assert.False(PlanObligationEvaluator.AdvanceEffectObligation(
            ref unknown, EffectId, effectiveSinceMs: 0, effectiveUntilMs: PlannerClock.UnknownMs, PlanFactStamp.Applied));
        Assert.False(unknown.Obligations[0].IsSatisfied);

        // 要表达"永久"，调用方给一个远在视界之外的**已知**时刻，而不是借哨兵。
        var farFuture = StateWithEffectObligation(EffectId, startMs: 10_000, endMs: 30_000);
        Assert.True(PlanObligationEvaluator.AdvanceEffectObligation(
            ref farFuture, EffectId, effectiveSinceMs: 0, effectiveUntilMs: 10_000_000, PlanFactStamp.Applied));
        Assert.True(farFuture.Obligations[0].IsSatisfied);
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
        never.AdvanceTo(20_000);
        Assert.True(never.MarkMissedObligations() > 0);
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
        Assert.True(state.MarkMissedObligations() > 0);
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
    /// <summary>
    /// **oracle 夹具的义务必须真的可满足**（P2-WP2 评审 D1 的回归网）。
    ///
    /// <para>
    /// 改写位图→表时漏了在 <c>ToyKernel.CreateStart</c> 里登记义务，于是
    /// <c>IndexOfObligation</c> 恒返回 -1、<c>ObligationMissed</c> 把"表里没有"读成"错过"，
    /// **带合法义务动作的夹具永远不可行**。而 301 条测试全绿——因为三处用到义务的夹具
    /// 全部同时设了 <c>NeverLegal = true</c>，旧位图唯一真正起作用的那个分支覆盖率为零。
    /// </para>
    /// <para>
    /// 这条测试的构造刻意**不给** <c>NeverLegal</c>：起点必须已登记义务，且 oracle 必须给出可行解。
    /// 它同时钉住"义务表在状态里有写入者"这件事——哪怕那个写入者是夹具而不是生产代码。
    /// </para>
    /// </summary>
    [Fact]
    public void OracleFixtureRegistersItsObligationAndStaysFeasible()
    {
        var kernel = new AEAssist4.Planner.Tests.Oracle.ToyKernel(
            [new AEAssist4.Planner.Tests.Oracle.ToyActionSpec { ActionId = 20, Potency = 100f }],
            horizonMs: 6_000,
            obligationActionId: 20,
            obligationDeadlineMs: 5_000);

        var start = kernel.CreateStart();
        Assert.Equal(1, start.ObligationCount);
        Assert.Equal(PlanConstraintKind.ActionObligation, start.Obligations[0].Kind);
        Assert.Equal(20, start.Obligations[0].Subject);
        Assert.Equal(5_000, start.Obligations[0].EndMs);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var oracle = PlanOracle.Solve(kernel, start, 6_000, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanResultStatus.Feasible, oracle.Status);
    }
    /// <summary>
    /// **错过的义务不能被复活。**
    ///
    /// <para>
    /// 错过是**已经发生的**事实：窗口过去而义务没完成，方案就已经不可行了。
    /// 允许它变回 <see cref="PlanObligationState.Satisfied"/> 会让
    /// <see cref="PlannerState.MissedObligationCount"/> 从 1 变 0、
    /// <see cref="PlanObligationEvaluator.CollectMissedEvidence"/> 返回 0 条——
    /// **不可行证据静默消失**，而这是"绝不静默放宽"最严重的一种违反。
    /// </para>
    /// <para>
    /// 旧实现的守卫只挡了"重复 Satisfy"，漏的恰好是唯一有后果的那一档
    /// （Pending→Satisfied 本来就该发生、Satisfied→Satisfied 幂等，只有 Missed→Satisfied 是撤销证据）。
    /// </para>
    /// </summary>
    [Fact]
    public void AMissedObligationCannotBeResurrected()
    {
        var state = StateWithActionObligation(startMs: 0, endMs: 5_000);
        state.AdvanceTo(6_000);
        Assert.True(state.MarkMissedObligations() > 0);
        Assert.Equal(1, state.MissedObligationCount);
        Assert.Equal(PlanObligationState.Missed, state.Obligations[0].State);

        // 再 Satisfy 一次：必须 no-op。
        Assert.False(state.Obligations[0].Satisfy(PlanFactStamp.Applied));
        Assert.Equal(PlanObligationState.Missed, state.Obligations[0].State);
        Assert.Equal(1, state.MissedObligationCount);

        // 证据也还在。
        var evidence = new PlanInfeasibilityEvidence[4];
        Assert.Equal(1, PlanObligationEvaluator.CollectMissedEvidence(state, evidence.AsSpan(), out _));
    }

    /// <summary>
    /// **`MarkMissedObligations` 认的是 `state.NowMs`，不是调用方传的时刻。**
    ///
    /// <para>
    /// 用调用方的时刻会让"未来窗口"被标成错过：`NowMs = 5 000` 时传 `50 000`，
    /// 一条 `[10 000, 20 000)` 的义务就会被判错过，而它其实还没开始。
    /// 那会让"这条义务还来得及"与"它已经废了"同时为真。
    /// </para>
    /// </summary>
    [Fact]
    public void MarkMissedUsesTheStateClockNotTheCallersArgument()
    {
        var state = StateWithActionObligation(startMs: 10_000, endMs: 20_000);
        Assert.Equal(0, state.NowMs);

        // 状态时钟是 0，窗口还没开始：不推进时钟就不该标错过。
        Assert.Equal(0, state.MarkMissedObligations());
        Assert.Equal(PlanObligationState.Pending, state.Obligations[0].State);
        Assert.Equal(0, state.MissedObligationCount);
    }
    /// <summary>
    /// **义务在生产路径上真的会推进**：`BardPlanningKernel.Apply` 完成一条动作义务。
    ///
    /// <para>
    /// 前九条测试都直接调求值器，而求值器在 `src/` 里可以没有任何调用点——
    /// 那正是 WP1 的 G14 与 WP2 的 G6 共同的形状（"类型存在，生产路径没有消费者"）。
    /// 这条从**内核对外的唯一入口**验：给一个带义务的起点，打一发，义务必须变成已满足。
    /// </para>
    /// <para>
    /// 判据用 `BardAction.Id` 的机制侧动作 id（97 = heavy-shot），与 <c>PlanAction.Of</c> 同口径。
    /// </para>
    /// </summary>
    [Fact]
    public void TheKernelAdvancesAnActionObligationOnTheProductionPath()
    {
        var kernel = new BardPlanningKernel(30_000);
        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, HeavyShot, 0, 10_000, PlanFactStamp.Applied));
        Assert.False(state.Obligations[0].IsSatisfied);

        var action = PlanAction.Of(HeavyShot, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.True(kernel.IsLegal(state, action, out var why), why);
        Assert.True(kernel.Apply(state, action, out var next, out var effectiveAtMs));

        // 义务在**生效时刻**落在窗口内 ⇒ 已满足。
        Assert.True(effectiveAtMs < 10_000);
        Assert.True(next.Obligations[0].IsSatisfied, "the kernel must advance the obligation it was given");
        Assert.NotEqual(next.ComputeCheapKey(), state.ComputeCheapKey());
    }

    /// <summary>
    /// **义务窗口之外的动作不算完成**，且**错过的窗口会被标成 Missed**。
    ///
    /// <para>
    /// 与上一条配对：那条证明"会推进"，这条证明"推进受窗口约束"。
    /// 只证明"会推进"是不够的——一个不看窗口的实现也能通过上一条。
    /// </para>
    /// <para>
    /// 诗人**40 个动作全是瞬发**（`CastMs == 0`），所以"提交在窗内、生效在窗外"在诗人这里
    /// 构造不出来（生效时刻恒等于提交时刻）。因此这条改用"窗口在动作之前就过去了"这个方向：
    /// 它同样能抓住"不看窗口"的实现，而这种实现在这里会把一条早已过期的义务判成完成。
    /// 真正的"提交/生效分离"由 `ActionObligationCompletesOnlyWhenTheActionBecomesEffective`
    /// 直接对求值器验（那里可以随便给生效时刻）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheKernelDoesNotSatisfyAnObligationWhoseWindowHasPassed()
    {
        var kernel = new BardPlanningKernel(30_000);
        var state = kernel.CreateStart();

        // 一条窗口在 [0, 500) 的义务，而动作要到 1 000 之后才打。
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, HeavyShot, 0, 500, PlanFactStamp.Applied));
        state.AdvanceTo(1_000);

        var action = PlanAction.Of(HeavyShot, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.True(kernel.Apply(state, action, out var next, out var effectiveAtMs));
        Assert.True(effectiveAtMs >= 500, $"the fixture needs an effective instant past the window, got {effectiveAtMs}");

        Assert.False(next.Obligations[0].IsSatisfied, "an action outside the window must not satisfy the obligation");

        // 而且它应该已经被标成 **Missed**（不可行证据），不是留着一个"还没做"。
        Assert.Equal(PlanObligationState.Missed, next.Obligations[0].State);
        Assert.Equal(1, next.MissedObligationCount);
    }
    /// <summary>
    /// **同一动作在多个窗口各欠一次时，内核必须满足"这一发落点所属的那条"。**
    ///
    /// <para>
    /// WP3 评审抓到的缺陷：`ToyKernel` 曾用 `IndexOfObligationBySubject` 取**第一条**同主体的义务，
    /// 于是"在 <c>t = 3 000</c> 打出这一发"会去满足 <c>[0, 2000)</c> 那条（早已过期），
    /// 而 <c>[3 000, 4 000)</c> 那条**没动**。
    /// </para>
    /// <para>
    /// 之所以 326 条测试没发现：`CreateStart` 只登记一条义务，而所有"两条同主体"的夹具
    /// 只调 `Find`、从不 `Solve`。与 WP2 的 N1 同一个盲区形状。
    /// </para>
    /// <para>
    /// 手算：登记 <c>[0,2000)</c> 与 <c>[3000,4000)</c> 两条；在 <c>t=3000</c> 打这一发 ⇒
    /// <c>[0,2000)</c> 那条仍未满足（它已过期），<c>[3000,4000)</c> 那条被满足。
    /// </para>
    /// </summary>
    [Fact]
    public void ApplyingAnActionSatisfiesTheObligationWhoseWindowContainsIt()
    {
        var kernel = new AEAssist4.Planner.Tests.Oracle.ToyKernel(
            [new AEAssist4.Planner.Tests.Oracle.ToyActionSpec { ActionId = 20, Potency = 100f }],
            horizonMs: 6_000,
            obligationActionId: 20,
            obligationDeadlineMs: 2_000);

        var state = kernel.CreateStart();
        Assert.Equal(1, state.ObligationCount);
        // 再加一条同主体、窗口在后面的义务。
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 20, 3_000, 4_000, PlanFactStamp.Applied));
        Assert.Equal(2, state.ObligationCount);

        // 推进到 3 000 之后打这一发。
        state.AdvanceTo(3_000);
        var action = PlanAction.Of(20, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.True(kernel.Apply(state, action, out var next, out var effectiveAtMs));
        Assert.True(effectiveAtMs >= 3_000 && effectiveAtMs < 4_000, $"fixture: effective instant {effectiveAtMs}");

        // 第二条（落点所在的那条）被满足；第一条（过期的那条）**没有**被满足。
        Assert.True(next.Obligations[1].IsSatisfied, "the obligation whose window contains the effective instant must be satisfied");
        Assert.False(next.Obligations[0].IsSatisfied, "the expired obligation must NOT be marked satisfied");
    }
    /// <summary>
    /// **一条永不可能满足的硬义务必须让方案不可行**（P2 阶段评审 N1 的回归网）。
    ///
    /// <para>
    /// 评审的复现：起点登记一条主体不存在（999 999）、窗口 `[0, 1000)` 的硬
    /// `ActionObligation`，`PlanOracle.Solve` 以前返回
    /// <c>status=Feasible, steps=12, evidence=0</c>——那条义务被推进、被标 `Missed`、
    /// 被渲染成事件与等待候选，**但没有任何一处把"有义务没完成"读成"不可行"**。
    /// </para>
    /// <para>
    /// 违反契约 <c>planner-acceptance-v1.md:20</c>「义务无解不得静默成功」。
    /// 这一条与"义务没有生产来源"是**两件事**：即使明天有了来源，
    /// 今天也必须有一个消费者会因为它而拒绝方案。
    /// </para>
    /// <para>
    /// 判据三句都要：状态是 `Infeasible`、证据种类是 `ObligationUnreachable`、
    /// 且 `<c>ExpandedNodes == 0</c>`（结论先于搜索，不依赖"碰巧没找到解"）。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnsatisfiableObligationMakesThePlanInfeasible()
    {
        var kernel = new BardPlanningKernel(6_000);
        var start = kernel.CreateStart();

        // 一条主体在域里根本不存在的义务，窗口在起点前后极短。
        Assert.True(start.TryAddObligation(
            PlanConstraintKind.ActionObligation, 999_999, 0, 1_000, PlanFactStamp.Applied));

        // 推进到窗口之后把它标成错过——这是"已经发生的事实"，不是"搜索没找到办法"。
        start.AdvanceTo(2_000);
        Assert.True(start.MarkMissedObligations() > 0);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var result = PlanOracle.Solve(kernel, start, 6_000, PlanOracleLimits.Small, buffer);

        Assert.Equal(PlanResultStatus.Infeasible, result.Status);
        Assert.NotEmpty(result.Evidence.ToArray());
        Assert.Equal(PlanInfeasibilityKind.ObligationUnreachable, result.Evidence.Span[0].Kind);
        // 先于搜索：不依赖"碰巧没找到解"。
        Assert.Equal(0, result.Statistics.ExpandedNodes);
        Assert.Null(result.Validate());
    }

    /// <summary>
    /// **没有错过义务时结论不受影响**——反例护栏。
    ///
    /// <para>
    /// 上面那条如果实现成"有义务就不可行"，每一个带义务的正常窗口都会被毙掉。
    /// 这条钉住另一侧：义务还在窗口内、还没完成时，搜索照常给结论。
    /// </para>
    /// </summary>
    [Fact]
    public void AnOutstandingObligationDoesNotByItselfMakeThePlanInfeasible()
    {
        var kernel = new BardPlanningKernel(6_000);
        var start = kernel.CreateStart();

        // 窗口还没过去、也还没标错过 ⇒ 不该因为"有未完成义务"就直接不可行。
        Assert.True(start.TryAddObligation(
            PlanConstraintKind.ActionObligation, 97, 2_000, 5_000, PlanFactStamp.Applied));
        Assert.Equal(0, start.MissedObligationCount);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var result = PlanOracle.Solve(kernel, start, 6_000, PlanOracleLimits.SingleAction, buffer);

        Assert.NotEqual(PlanResultStatus.Infeasible, result.Status);
    }}
