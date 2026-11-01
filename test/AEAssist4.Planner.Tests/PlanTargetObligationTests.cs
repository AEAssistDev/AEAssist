using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **目标面义务**（<see cref="PlanConstraintKind.TargetObligation"/>）：窗口内至少要有 N 次效果
/// 落在敌对目标上。
///
/// <para>
/// 这一格是为了回答 P3 退出条件里"含目标"那条**且不被点名逼出来**。原来的处境：
/// `ActionObligation` 按定义必须点名一个动作 id，于是"方案里有带目标动作"这件事只能靠
/// "注入一条点名 id 的义务"逼出来——而那份证据是伪造的（把 id 换成域里不存在的值，
/// `hostile` 立刻回到 0），同时点名 id 违反 §10.2 "不提供职业优先级"。
/// </para>
/// <para>
/// 这一组钉三件事：① 它**不认动作 id**（换任何一条带目标动作都算）；② 它**不认自我 buff**
/// （这是"可信"的全部内容）；③ 它在真实诗人内核上真的会让方案里出现带目标动作。
/// </para>
/// </summary>
public sealed class PlanTargetObligationTests
{
    // 真实诗人内核 + 一个可攻击敌人。视界与动作上限取得足够宽松，
    // 好让"有没有带目标动作"由收益模型决定，而不是被预算挤掉。
    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        // 敌人身份 7/1：与其余教师测试同一个夹具，便于横向比较。
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>
    /// **数义务窗口内的落地次数。**
    ///
    /// 全局计数在"候选域修好之后"已经不是义务的判据了：最优解本来就会打几发
    /// 带目标动作，义务要求的是"这几发里有多少落在窗口内"。
    /// </summary>
    private static int CountTargetedInWindow(PlanResult result, long fromMs, long toMs)
    {
        var targeted = 0;
        long now = 0;
        foreach (var step in result.Steps.ToArray())
        {
            if (step.IsAdvance)
            {
                now = step.AdvancedToMs;
                continue;
            }

            if (step.Action.IsWait)
            {
                now = step.Action.WaitUntilMs;
                continue;
            }

            if (!step.Action.Target.IsEnemy)
                continue;

            if (now >= fromMs && now < toMs)
                targeted++;
        }

        return targeted;
    }

    private static int CountTargetedActions(PlanResult result)
    {
        var targeted = 0;
        foreach (var step in result.Steps.ToArray())
        {
            if (step.IsAdvance || step.Action.IsWait)
                continue;
            if (step.Action.Target.IsEnemy)
                targeted++;
        }

        return targeted;
    }

    /// <summary>
    /// **不点名任何动作 id，也能把带目标动作逼进方案。**
    ///
    /// <para>
    /// 这是这一格存在的全部理由。判据两侧都钉：
    /// </para>
    /// <list type="number">
    /// <item><description>注入前 `targeted == 0`——否则"被迫"这个说法不成立，测试会变成空转；</description></item>
    /// <item><description>注入后 `targeted &gt;= requiredCount`——义务真的承重。</description></item>
    /// </list>
    /// <para>
    /// 而义务里**没有**任何动作 id：<c>TryAddTargetObligation(2, ...)</c> 只说了"两次"。
    /// 方案里出现的是哪两条带目标动作，完全由收益模型决定——这正是"没有职业优先级"的定义。
    /// </para>
    /// </summary>
    [Fact]
    public void ATargetObligationForcesTargetedActionsWithoutNamingAnActionId()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var limits = PlanOracleLimits.Small;

        // ① 不注入：这个起点上最优解**在义务窗口里**不含带目标动作。
        //
        // **判据必须按窗口量，不能按全局量。**
        //
        // 修完"候选域里混进了已被替换的低级动作"之后，最优解在全局上本来就有
        // 3 发带目标动作（`3560` 伶牙俐齿），全局计数 `== 0` 恒假——那量的是
        // "场上有没有敌人"，不是"义务承不承重"。窗口内的计数才是义务真正管的事：
        // 实测基线 `inWindow = 2`，而 `requiredCount = 4` 时注入后 `inWindow = 4`。
        var plain = PlanOracle.Solve(kernel, start, start.NowMs + 16_000, limits, buffer);
        Assert.Equal(PlanResultStatus.Feasible, plain.Status);
        var baselineInWindow = CountTargetedInWindow(plain, 2_000, 14_000);
        Assert.Equal(2, baselineInWindow);

        // ② 注入一条**不点名 id** 的目标面义务：窗口 [2000, 14000) 内至少落地 4 次。
        //    基线已经是 2 次，所以这条义务要求搜索**再腾出两发**——它真的承重。
        var injected = start;
        Assert.True(injected.TryAddTargetObligation(
            requiredCount: 4,
            startMs: start.NowMs + 2_000,
            endMs: start.NowMs + 14_000,
            PlanFactStamp.Observed));

        var forced = PlanOracle.Solve(kernel, injected, injected.NowMs + 16_000, limits, buffer);
        Assert.Equal(PlanResultStatus.Feasible, forced.Status);
        var forcedInWindow = CountTargetedInWindow(forced, 2_000, 14_000);
        Assert.True(
            forcedInWindow >= 4,
            $"the target obligation requires 4 landed effects inside [2000,14000) but the plan has " +
            $"{forcedInWindow} (baseline was {baselineInWindow})");
        Assert.True(
            forcedInWindow > baselineInWindow,
            $"the obligation must actually change the plan: baseline {baselineInWindow}, forced {forcedInWindow}");
    }

    /// <summary>
    /// **"有目标"不等于"目标是敌人"。**
    ///
    /// <para>
    /// 这条钉的是本项目最容易搞错的一个前提：**每一个技能都有目标**。目标的形式有几种——
    /// 以自己为目标、以某个敌人为目标、以自己或队友为目标、以周围一群为目标、
    /// 以一个地面位置为目标。所以"这一发有目标"恒为真、筛不出任何东西；
    /// 而"这一发瞄的是敌人"才是目标面义务要的判据。
    /// </para>
    /// <para>
    /// <b>而且目标 ≠ 效果范围。</b> 一个以自身为目标的技能可以给全队友上 buff
    /// ——那是"效果覆盖了谁"，不是"这一发瞄的是谁"。两件事若压成一个判据，
    /// "我给自己上了个全队 buff"就会被算成"我打了敌人"。
    /// </para>
    /// <para>
    /// 判据：把目标从 <see cref="PlanTargetKind.Self"/> 换成
    /// <see cref="PlanTargetKind.Enemy"/>，同一条动作、同一个时刻，结论必须翻转。
    /// 只断言"敌人算"会让这条测试通过而自我 buff 也算——两侧都要钉。
    /// </para>
    /// </summary>
    [Fact]
    public void HavingATargetIsNotTheSameAsTargetingAnEnemy()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        Assert.True(state.TryAddTargetObligation(1, 1_000, 9_000, PlanFactStamp.Observed));

        var enemy = PlanTargetId.For(7UL, 1);

        // ① 以自己为目标：**这一发是有目标的**（目标就是自己），但它不是敌人 ⇒ 不计数。
        var selfAimed = state;
        Assert.False(
            PlanObligationEvaluator.AdvanceTargetObligation(ref selfAimed, PlanTargetId.None, 3_000, PlanFactStamp.Applied));
        Assert.Equal(0, selfAimed.Obligations[0].Progress);

        // ② 以敌人为目标：同一动作、同一时刻 ⇒ 计数。
        var enemyAimed = state;
        Assert.True(
            PlanObligationEvaluator.AdvanceTargetObligation(ref enemyAimed, enemy, 3_000, PlanFactStamp.Applied));
        Assert.Equal(1, enemyAimed.Obligations[0].Progress);

        // ③ 两个目标形式在 `PlanAction` 上必须可区分：Self 与 Enemy 不是同一个目标。
        var selfAction = PlanAction.Of(100, PlanActionKind.Gcd, PlanTarget.Self);
        var enemyAction = PlanAction.Of(100, PlanActionKind.Gcd, PlanTarget.EnemyOf(enemy));
        Assert.NotEqual(selfAction.Target, enemyAction.Target);
        Assert.False(selfAction.Target.IsEnemy);
        Assert.True(enemyAction.Target.IsEnemy);
    }

    /// <summary>
    /// **联合支持方案检查也必须只认敌人为目标。**
    ///
    /// <para>
    /// `PlanSupportReachability` 是 oracle 在搜索**之前**跑的"存在一个动作集合同时满足全部
    /// 未完成义务吗"。它对 <see cref="PlanConstraintKind.TargetObligation"/> 的判据若写成
    /// "这一发有目标"，那么**任何**动作都算覆盖——于是这项检查对目标面义务恒返
    /// `Reachable`，等于没查。而它是判定 `Indeterminate`/`OptimalityProven` 的输入之一，
    /// 静默恒真会让"已证最优"建立在一项空检查上。
    /// </para>
    /// <para>
    /// 判据两侧：目标是敌人 ⇒ `Reachable`；把同一条义务放在一个**没有敌人**的起点上
    /// （只有自我 buff 可打）⇒ 不能是 `Reachable`。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSupportCheckOnlyCountsEnemyTargetsForATargetObligation()
    {
        var kernel = new BardPlanningKernel(60_000);

        // ① 有可攻击敌人 ⇒ 域里有带目标动作 ⇒ 支持方案存在。
        var withEnemy = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref withEnemy, PlanTargetId.For(7UL, 1));
        Assert.True(withEnemy.TryAddTargetObligation(1, withEnemy.NowMs + 1_000, withEnemy.NowMs + 30_000, PlanFactStamp.Observed));

        var reachable = PlanSupportReachability.Find(kernel, withEnemy, maxActions: 4, maxExpansions: 4_000, out var plan);
        Assert.Equal(PlanSupportVerdict.Reachable, reachable);
        Assert.True(plan.Actions.Length > 0);
        // 方案里挑出来的那几发**必须**瞄敌人——若判据写成"有目标即可"，
        // 它会挑一条自我 buff（自我 buff 在诗人域里数量占优）。
        foreach (var action in plan.Actions)
            Assert.True(action.Target.IsEnemy, "the support plan must pick enemy-aimed actions");

        // ② 同一个起点的目标表清空 ⇒ 带目标动作整类缺席 ⇒ 不可能覆盖一条目标面义务。
        var withoutEnemy = kernel.CreateStart();
        Assert.True(withoutEnemy.TryAddTargetObligation(1, withoutEnemy.NowMs + 1_000, withoutEnemy.NowMs + 30_000, PlanFactStamp.Observed));

        var noTargets = PlanSupportReachability.Find(kernel, withoutEnemy, maxActions: 4, maxExpansions: 4_000, out _);
        Assert.NotEqual(PlanSupportVerdict.Reachable, noTargets);
    }

    /// <summary>
    /// **一条错过的目标面义务必须产出「点名」的不可行证据，并且带着进度。**
    ///
    /// <para>
    /// 这是这一格与"永远无法失败的义务"的分界线。契约要求不可行证据必须能追到具体哪一条
    /// （<see cref="PlanInfeasibilityEvidence.NamesIdentity"/>），而目标面义务的"主体"是次数
    /// 而不是 id，所以它的标签里必须额外带**做到几次**——只说"要 3 次"而不说"做到了 0 次"，
    /// 读者无法区分"差一点"与"完全没动"。
    /// </para>
    /// <para>
    /// 走的是**内核的时间推进**（<see cref="BardMechanics.AdvanceTo"/>），不是直接改
    /// <c>NowMs</c>：错过标记由推进路径负责，绕过它就测不到生产路径。
    /// </para>
    /// </summary>
    [Fact]
    public void AMissedTargetObligationProducesNamedEvidenceWithProgress()
    {
        var kernel = new BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref seed, PlanTargetId.For(7UL, 1));

        // 窗口 [1000, 2000) 内要落地 3 次：起点上一个 GCD 都做不到，必然错过。
        Assert.True(seed.TryAddTargetObligation(3, 1_000, 2_000, PlanFactStamp.Observed));

        // 用内核的推进路径越过窗口末端（它会调用 `MarkMissedObligations`）。
        BardMechanics.AdvanceTo(ref seed, 5_000);
        Assert.Equal(1, seed.MissedObligationCount);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var result = PlanOracle.Solve(kernel, seed, seed.NowMs + 10_000, PlanOracleLimits.Small, buffer);

        Assert.Equal(PlanResultStatus.Infeasible, result.Status);
        Assert.True(result.Evidence.Length > 0, "an infeasible result must carry evidence");

        var evidence = result.Evidence.Span[0];
        Assert.Equal(PlanInfeasibilityKind.ObligationUnreachable, evidence.Kind);
        Assert.True(evidence.NamesIdentity, "the evidence must name which obligation was missed");
        // 标签里既有"要几次"也有"做到几次"。
        Assert.Contains("progress=", evidence.Detail, StringComparison.Ordinal);
        Assert.Contains("TargetObligation", evidence.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// **自我 buff 不能满足目标面义务。** 这是"可信"的全部内容。
    ///
    /// <para>
    /// 反例护栏：如果判据写成"动作生效了就记一次"（而不是"瞄的是敌人"），
    /// 那么一条只要 1 次的目标面义务会被第一条自我 buff 直接满足，
    /// 于是"含目标"的证据又会变成假的——而读数上看不出任何差别。
    /// </para>
    /// <para>
    /// 判据：一条**要求次数超过域里带目标动作可打次数**的义务必须失败（`Infeasible`），
    /// 而不是被自我 buff 悄悄满足。这里要求 99 次，域里绝不可能打到。
    /// </para>
    /// </summary>
    [Fact]
    public void SelfBuffsDoNotCountTowardsATargetObligation()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var impossible = start;
        Assert.True(impossible.TryAddTargetObligation(
            requiredCount: 99,
            startMs: start.NowMs + 1_000,
            endMs: start.NowMs + 16_000,
            PlanFactStamp.Observed));

        var result = PlanOracle.Solve(kernel, impossible, impossible.NowMs + 16_000, PlanOracleLimits.Small, buffer);

        // 99 次目标落地在这个视界里做不到 ⇒ 必须**不是**可行解。
        // 若自我 buff 也计数，这个起点上域极宽，早就会被满足了。
        Assert.NotEqual(PlanResultStatus.Feasible, result.Status);
    }

    /// <summary>
    /// **次数是累计的、且到了就满足；过了就错过。** 三种状态必须互不混淆。
    ///
    /// <para>
    /// 这条不跑搜索，只钉槽位语义——因为"1 次 / 2 次 / 3 次"与"满足"之间的边界
    /// 是这一格唯一容易写错的地方（`>=` 写成 `&gt;` 会让要求 2 次实际要 3 次，
    /// 而它在任何"方案里有没有带目标动作"的读数上都看不出来）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheCountIsCumulativeAndSatisfiesExactlyAtTheRequirement()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        Assert.True(state.TryAddTargetObligation(2, 1_000, 9_000, PlanFactStamp.Observed));

        Assert.Equal(1, state.ObligationCount);
        var slot = state.Obligations[0];
        Assert.Equal(PlanConstraintKind.TargetObligation, slot.Kind);
        Assert.Equal(2, slot.RequiredCount);
        Assert.Equal(0, slot.Progress);
        Assert.True(slot.IsCounting);
        Assert.False(slot.HasReachedRequiredCount);

        var enemy = PlanTargetId.For(7UL, 1);

        // 自我 buff（None 目标）不算。
        Assert.False(PlanObligationEvaluator.AdvanceTargetObligation(ref state, PlanTargetId.None, 2_000, PlanFactStamp.Applied));
        Assert.Equal(0, state.Obligations[0].Progress);

        // 第一次落地：还没满足。
        Assert.True(PlanObligationEvaluator.AdvanceTargetObligation(ref state, enemy, 3_000, PlanFactStamp.Applied));
        Assert.Equal(1, state.Obligations[0].Progress);
        Assert.False(state.Obligations[0].IsSatisfied);

        // 第二次落地：**恰好**在要求处满足（要求 2 就是 2，不是 3）。
        Assert.True(PlanObligationEvaluator.AdvanceTargetObligation(ref state, enemy, 4_000, PlanFactStamp.Applied));
        Assert.Equal(2, state.Obligations[0].Progress);
        Assert.True(state.Obligations[0].IsSatisfied);
        Assert.True(state.Obligations[0].HasReachedRequiredCount);
        Assert.Equal(0, state.MissedObligationCount);

        // 已满足之后不再累加：否则"这一格能被重复计入"，任何按进度判定的调用方都会漂。
        Assert.False(PlanObligationEvaluator.AdvanceTargetObligation(ref state, enemy, 5_000, PlanFactStamp.Applied));
        Assert.Equal(2, state.Obligations[0].Progress);
    }

    /// <summary>
    /// **窗口外的落地不计次；窗口过去没落够就是错过（不可行证据）。**
    ///
    /// <para>
    /// 两个判据各自都会静默出错：不判窗口，"窗口内落够 N 次"退化成"整场落够 N 次"；
    /// 不判错过，义务永远不会变 <see cref="PlanObligationState.Missed"/>，
    /// 于是 <c>CandidateActions</c> 里"已错过 ⇒ 返回 0"那条判据永远不触发。
    /// </para>
    /// </summary>
    [Fact]
    public void ALandingOutsideTheWindowDoesNotCountAndAnExpiredCountIsMissed()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        Assert.True(state.TryAddTargetObligation(1, 4_000, 8_000, PlanFactStamp.Observed));
        var enemy = PlanTargetId.For(7UL, 1);

        // 窗口之前：合法但**不计数**。
        Assert.False(PlanObligationEvaluator.AdvanceTargetObligation(ref state, enemy, 1_000, PlanFactStamp.Applied));
        Assert.Equal(0, state.Obligations[0].Progress);

        // 时间推过窗口末端 ⇒ 错过。
        state.AdvanceTo(9_000);
        Assert.Equal(1, state.MarkMissedObligations());
        Assert.Equal(1, state.MissedObligationCount);

        // 错过之后窗口内再落地也不能复活。
        //
        // **注意这里是空的。** 第七次评审 M7/M8 指出：原来这一格只在这里断言，
        // 而落点 `9 000` 已经在窗口 `[4 000, 8 000)` 之外，于是 `IsOpenAt` **自己**就
        // 把这次落地挡掉了——`Missed` 守卫写不写，这条断言都过。
        // 真正的守卫覆盖在下面那条测试里（用**窗口内**的落点去撞 Missed）。
        state.AdvanceTo(9_000);
        Assert.False(PlanObligationEvaluator.AdvanceTargetObligation(ref state, enemy, 9_000, PlanFactStamp.Applied));
        Assert.Equal(PlanObligationState.Missed, state.Obligations[0].State);
        Assert.Equal(1, state.MissedObligationCount);
    }

    /// <summary>
    /// **错过之后即使落点在窗口内也不能复活**——这条才是 `Missed` 守卫的**真正**覆盖。
    ///
    /// <para>
    /// 第七次评审 M7/M8：`RecordProgress` 里的 `State is Satisfied or Missed` 守卫
    /// 与求值器里的同类守卫**同时删掉**，全套测试仍然全绿。原因是唯一那条
    /// "不能复活"的断言用的落点 `9 000` 落在已关闭的窗口 `[4 000, 8 000)` 之外，
    /// 于是 `IsOpenAt` 独立地挡住了它，守卫根本没有被行使。
    /// </para>
    /// <para>
    /// 这条绕开窗口判据，直接构造"错过后又出现一次窗口内落点"这种状态：
    /// 先让义务错过，再把状态时钟**退回**窗口内（模拟"同一条义务在另一个分支里仍然开着"
    /// ——搜索是树，一个节点的错过不代表所有分支都错过），然后落地。
    /// 判据是 `Progress` 与 `State` **都不许动**。
    /// </para>
    /// <para>
    /// 同时直接测槽位入口 <see cref="PlanObligationSlot.RecordProgress"/>：
    /// 它是求值器与任何未来调用方共用的那一层守卫，绕开它去测等于只测了一个调用点。
    /// </para>
    /// </summary>
    [Fact]
    public void AMissedTargetObligationCannotBeRevivedEvenFromInsideItsWindow()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        Assert.True(state.TryAddTargetObligation(1, 4_000, 8_000, PlanFactStamp.Observed));
        var enemy = PlanTargetId.For(7UL, 1);

        // ① 让义务错过。
        state.AdvanceTo(9_000);
        Assert.Equal(1, state.MarkMissedObligations());
        Assert.Equal(PlanObligationState.Missed, state.Obligations[0].State);

        // ② 把时钟退回窗口内（`AdvanceTo` 不允许倒流，所以直接改 NowMs——
        //    这条测试考的是**守卫**，不是时钟契约）。
        state.NowMs = 5_000;
        Assert.True(state.Obligations[0].IsOpenAt(5_000), "the landing point must be inside the window");

        // ③ 窗口内落地：不能复活。
        Assert.False(
            PlanObligationEvaluator.AdvanceTargetObligation(ref state, enemy, 5_000, PlanFactStamp.Applied),
            "a missed obligation must not record progress even from inside its window");
        Assert.Equal(PlanObligationState.Missed, state.Obligations[0].State);
        Assert.Equal(0, state.Obligations[0].Progress);
        Assert.Equal(1, state.MissedObligationCount);

        // ④ 槽位入口本身也守住（求值器只是它的一个调用点）。
        var slot = state.Obligations[0];
        Assert.False(slot.RecordProgress(PlanFactStamp.Applied), "RecordProgress must refuse a missed slot");
        Assert.Equal(PlanObligationState.Missed, slot.State);
        Assert.Equal(0, slot.Progress);

        // ⑤ 已满足的槽位同样不再累加（否则"这一格能被重复计入"）。
        var satisfied = default(PlannerState);
        satisfied.NowMs = 0;
        Assert.True(satisfied.TryAddTargetObligation(1, 1_000, 9_000, PlanFactStamp.Observed));
        Assert.True(PlanObligationEvaluator.AdvanceTargetObligation(ref satisfied, enemy, 3_000, PlanFactStamp.Applied));
        Assert.True(satisfied.Obligations[0].IsSatisfied);
        Assert.False(satisfied.Obligations[0].RecordProgress(PlanFactStamp.Applied));
        Assert.Equal(1, satisfied.Obligations[0].Progress);
    }

    /// <summary>
    /// **一条要求 0 次的目标面义务在登记那一刻就该被拒绝。**
    ///
    /// <para>
    /// 它会是义务表里唯一一条**永远不会失败**的义务（登记即满足、永远不会被标错过），
    /// 于是"有义务"与"没有义务"在读数上同形，而它照样占一格容量。
    /// </para>
    /// </summary>
    [Fact]
    public void AZeroRequirementIsRejected()
    {
        var state = default(PlannerState);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => state.TryAddTargetObligation(0, 1_000, 2_000, PlanFactStamp.Observed));
        Assert.Equal(0, state.ObligationCount);

        // 反向：**通用门不接受累计型**。`TargetObligation` 的主体是次数，
        // 从通用门进来会让调用方把动作 id 存进 `Subject`（M2）。
        Assert.Throws<ArgumentOutOfRangeException>(
            () => state.TryAddObligation(
                PlanConstraintKind.TargetObligation, 7406, 1_000, 2_000, PlanFactStamp.Observed, requiredCount: 2));

        // 而非累计型带一个次数是"两个真相"，同样拒绝。
        Assert.Throws<ArgumentOutOfRangeException>(
            () => state.TryAddObligation(
                PlanConstraintKind.ActionObligation, 100, 1_000, 2_000, PlanFactStamp.Observed, requiredCount: 2));
    }

    /// <summary>
    /// **两条进度不同、其余全同的状态不是同一个节点。**
    ///
    /// <para>
    /// 这条钉的是搜索的**记忆**：只比 <see cref="PlanObligationState"/> 而不比
    /// <see cref="PlanObligationSlot.Progress"/>，会让"已经落过一次地"与"还没落地"判成同一个节点，
    /// 于是搜索会把同一个分支重走一遍、把已落地的算成没落地——而次数上限永远达不到，
    /// 义务在真实域上**静默地**永不可能满足（没有断言会红，只是方案里从来不出现带目标动作）。
    /// </para>
    /// <para>
    /// 变异验证：去掉 <c>ValueEquals</c> 里比进度的那一行，这条会红。
    /// </para>
    /// </summary>
    [Fact]
    public void TwoStatesThatDifferOnlyInProgressAreDifferentNodes()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        Assert.True(state.TryAddTargetObligation(2, 1_000, 9_000, PlanFactStamp.Observed));

        var oneLanded = state;
        var enemy = PlanTargetId.For(7UL, 1);
        Assert.True(PlanObligationEvaluator.AdvanceTargetObligation(ref oneLanded, enemy, 3_000, PlanFactStamp.Applied));

        // 两者此刻的 `State` 都是 `Pending`——差别**只在** `Progress`。
        Assert.Equal(PlanObligationState.Pending, state.Obligations[0].State);
        Assert.Equal(PlanObligationState.Pending, oneLanded.Obligations[0].State);
        Assert.Equal(0, state.Obligations[0].Progress);
        Assert.Equal(1, oneLanded.Obligations[0].Progress);

        Assert.False(
            state.ValueEquals(oneLanded),
            $"states with different progress must not compare equal " +
            $"(progress {state.Obligations[0].Progress} vs {oneLanded.Obligations[0].Progress}, " +
            $"required {state.Obligations[0].RequiredCount} vs {oneLanded.Obligations[0].RequiredCount})");
        Assert.NotEqual(state.ComputeCheapKey(), oneLanded.ComputeCheapKey());
    }

    /// <summary>
    /// **两条约束的 <c>Subject</c> 数值相等，不等于约束同一个主体。**
    ///
    /// <para>
    /// 目标面义务的 <c>Subject</c> 是"要落几次"。若冲突检测按数值相等去比，
    /// 一条"要落 2 次"的义务与一条"禁止动作 #2"的禁令会被报成冲突——
    /// 而假冲突会把可行方案说成不可行，这是契约里最贵的一类错误。
    /// </para>
    /// <para>
    /// 这里还要**反向自检**：同样两条约束，把目标面义务换成普通的
    /// <see cref="PlanConstraintKind.ActionObligation"/> 就**必须**报出冲突。
    /// 少了这一半，"检测不到冲突"与"检测器根本没在跑"就同形了。
    /// </para>
    /// </summary>
    [Fact]
    public void ATargetObligationNeverPretendsToConstraintAnActionSubject()
    {
        // 缓冲区是 `PlanConstraintConflict[]`（不是 `stackalloc`：它是托管记录类型）。
        var conflicts = new PlanConstraintConflict[PlanCapacity.ConstraintConflicts];

        var withTargetObligation = new PlanConstraintSet();
        withTargetObligation.Add(PlanConstraint.Create(
            PlanConstraintKind.TargetObligation, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 2, startMs: 0, endMs: 10_000, source: "two landed effects"));
        withTargetObligation.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 2, startMs: 0, endMs: 10_000, source: "action 2 is banned"));

        var count = withTargetObligation.DetectConflicts(conflicts, out var truncated);
        Assert.False(truncated);
        Assert.Equal(0, count);

        // 反向自检：同一个 `Subject`，换成动作义务 ⇒ 必须报冲突。
        var withActionObligation = new PlanConstraintSet();
        withActionObligation.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionObligation, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            subject: 2, startMs: 0, endMs: 10_000, source: "action 2 must land"));
        withActionObligation.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 2, startMs: 0, endMs: 10_000, source: "action 2 is banned"));

        var detected = withActionObligation.DetectConflicts(conflicts, out var detectedTruncated);
        Assert.False(detectedTruncated);
        Assert.Equal(1, detected);
    }
}
