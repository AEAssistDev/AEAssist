using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **联合支持方案检查**：存在一个动作集合同时满足全部未完成义务吗？
///
/// <para>
/// 这一组守的是"每个义务各留一个资源"这个错误读法。计划 §8.4 要求
/// "**至少一套支持方案仍可达**"，而那句话问的是"存在一个集合"。
/// </para>
/// <para>
/// 两种错误读法各有对应的一侧测试：
/// </para>
/// <list type="bullet">
/// <item><description><b>假 Reachable</b>（好消息，更难发现）：两条窗口不相交的义务被同一个动作覆盖。
/// 由 <see cref="TwoObligationsInDisjointWindowsNeedTwoActions"/> 钉。</description></item>
/// <item><description><b>假 Unreachable/GreedyFailed</b>（把"我没算完"读成"不存在"）：
/// 由 <see cref="VerdictSeparatesGreedyFailureFromIndeterminate"/> 与
/// <see cref="AnIndeterminateObligationIsIndeterminateNotSilence"/> 钉。</description></item>
/// </list>
/// </summary>
public sealed class PlanSupportReachabilityTests
{
    /// <summary>
    /// **一个动作能覆盖两条义务时，方案只需要 1 个动作。**
    ///
    /// <para>
    /// 两条义务主体都是动作 7、窗口都含 0（<c>[0,1000)</c> 与 <c>[0,2000)</c>），
    /// 所以一发落在 t=0 的动作同时满足它们。
    /// </para>
    /// </summary>
    [Fact]
    public void OneMitigationCanCoverTwoEvents()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 7, Potency = 100f }], horizonMs: 10_000);
        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 2_000, PlanFactStamp.Applied));
        Assert.Equal(2, state.ObligationCount);

        var verdict = PlanSupportReachability.Find(kernel, state, 4, 64, out var plan);

        Assert.Equal(PlanSupportVerdict.Reachable, verdict);
        Assert.Single(plan.Actions);
        Assert.Equal(7, plan.Actions[0].ActionId);
        Assert.Single(plan.ActionTimesMs);
        Assert.Equal(0, plan.ActionTimesMs[0]);
        Assert.Equal(2, plan.CoveredObligations.Length);
    }

    /// <summary>
    /// **两条义务的窗口不相交时，一个动作覆盖不了它们——必须两个。**
    ///
    /// <para>
    /// 这是 WP3 评审抓到的 blocker 的回归网。旧实现只比 <c>Subject == ActionId</c>、
    /// **不看窗口**，于是 <c>[0,1000)</c> 与 <c>[20000,21000)</c> 被同一个动作 7 "覆盖"，
    /// 报出一个**假 Reachable**。而一发动作只有一个落点，不可能同时在两个不相交的窗口里。
    /// </para>
    /// <para>
    /// <b>假 Reachable 比假 Unreachable 更危险</b>：它是好消息，没人会去复核，
    /// 而它会让人以为"资源够用"。
    /// </para>
    /// </summary>
    [Fact]
    public void TwoObligationsInDisjointWindowsNeedTwoActions()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 7, Potency = 100f }], horizonMs: 30_000);
        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 20_000, 21_000, PlanFactStamp.Applied));

        var verdict = PlanSupportReachability.Find(kernel, state, 4, 64, out var plan);

        Assert.Equal(PlanSupportVerdict.Reachable, verdict);
        // **两个动作**，不是一个。旧实现会在这里报 1。
        Assert.Equal(2, plan.Actions.Length);
        Assert.Equal(2, plan.CoveredObligations.Length);
        Assert.Equal(2, plan.ActionTimesMs.Length);
        Assert.NotEqual(plan.ActionTimesMs[0], plan.ActionTimesMs[1]);
        Assert.Contains(0L, plan.ActionTimesMs);
        Assert.Contains(20_000L, plan.ActionTimesMs);
    }

    /// <summary>
    /// **替代资源进入方案之后，原来的预留被释放**——契约 `docs/plans/…:201` 逐字要求。
    /// </summary>
    [Fact]
    public void AlternativeHealerReleasesTheOriginalReservation()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 7, Potency = 100f },
                new ToyActionSpec { ActionId = 8, Potency = 100f }
            ],
            horizonMs: 10_000);

        var twoResources = kernel.CreateStart();
        Assert.True(twoResources.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(twoResources.TryAddObligation(
            PlanConstraintKind.ActionObligation, 8, 0, 2_000, PlanFactStamp.Applied));

        Assert.Equal(
            PlanSupportVerdict.Reachable,
            PlanSupportReachability.Find(kernel, twoResources, 4, 64, out var withBoth));
        Assert.Equal(2, withBoth.Actions.Length);

        // 替代品出现：两条义务都归 7（同窗口）。
        var oneResource = kernel.CreateStart();
        Assert.True(oneResource.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(oneResource.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 2_000, PlanFactStamp.Applied));

        Assert.Equal(
            PlanSupportVerdict.Reachable,
            PlanSupportReachability.Find(kernel, oneResource, 4, 64, out var withOne));
        Assert.Single(withOne.Actions);
        Assert.Equal(7, withOne.Actions[0].ActionId);

        // **8 不再出现在方案里**：原预留已释放。
        foreach (var action in withOne.Actions)
            Assert.NotEqual(8, action.ActionId);
    }

    /// <summary>
    /// **"覆盖最多"与"第一个能覆盖的"不同——靠执行顺序区分。**
    ///
    /// <para>
    /// 域顺序 8 在前；义务 A1、A2 归 7、A3 归 8。
    /// 覆盖最多先挑 7（覆盖 2 条）⇒ <c>[7, 8]</c>；第一个非零先挑 8 ⇒ <c>[8, 7]</c>。
    /// 两者动作数、覆盖条数都相同，**只有顺序不同**。
    /// </para>
    /// <para>
    /// （评审指出：在 <c>Covers</c> 为纯 id 相等时任意两个不同动作的覆盖集**互不相交**，
    /// 所以"选择哪个"不改变所需动作集合与条数——它只决定先后。那条观察是对的，
    /// 因此这条测试的判据只能是顺序。）
    /// </para>
    /// </summary>
    [Fact]
    public void MaxCoveragePicksTheWiderActionFirstNotTheEarlierOne()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 8, Potency = 100f },
                new ToyActionSpec { ActionId = 7, Potency = 100f }
            ],
            horizonMs: 10_000);

        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 2_000, PlanFactStamp.Applied));
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 8, 0, 3_000, PlanFactStamp.Applied));

        // 前置：域里 8 确实在 7 之前，否则这条测试什么都没证明。
        Span<PlanAction> domainProbe = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var probeCount = kernel.CandidateActions(state, domainProbe, out _);
        var order = new List<int>();
        for (var index = 0; index < probeCount; index++)
            order.Add(domainProbe[index].ActionId);
        Assert.True(
            order.IndexOf(8) < order.IndexOf(7),
            $"the fixture needs 8 before 7 in the domain, got [{string.Join(",", order)}]");

        Assert.Equal(
            PlanSupportVerdict.Reachable,
            PlanSupportReachability.Find(kernel, state, 4, 64, out var plan));

        Assert.Equal(2, plan.Actions.Length);
        Assert.Equal(7, plan.Actions[0].ActionId);
        Assert.Equal(8, plan.Actions[1].ActionId);
        Assert.Equal(3, plan.CoveredObligations.Length);
    }

    /// <summary>两条义务需要两个动作时才真的要两个——与第一条配对，防"总是返回 1 个"。</summary>
    [Fact]
    public void TwoObligationsNeedTwoActionsWhenNothingCoversBoth()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 7, Potency = 100f },
                new ToyActionSpec { ActionId = 8, Potency = 100f }
            ],
            horizonMs: 10_000);

        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 8, 0, 2_000, PlanFactStamp.Applied));

        Assert.Equal(
            PlanSupportVerdict.Reachable,
            PlanSupportReachability.Find(kernel, state, 4, 64, out var plan));
        Assert.Equal(2, plan.Actions.Length);
        Assert.Equal(2, plan.CoveredObligations.Length);
    }

    /// <summary>
    /// **`Indeterminate` 与 `GreedyFailed` 是两档，处置不同。**
    ///
    /// <para>
    /// 前者是"我没能力判或没算完"（提高上限 / 补数据可能有用），
    /// 后者是"算完了、这个贪心没找到"（换算法可能有用）。
    /// </para>
    /// </summary>
    [Fact]
    public void VerdictSeparatesGreedyFailureFromIndeterminate()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 7, Potency = 100f }], horizonMs: 30_000);

        // ① 算完了、找不到：义务指向域里没有的动作 99 ⇒ GreedyFailed。
        var greedy = kernel.CreateStart();
        Assert.True(greedy.TryAddObligation(
            PlanConstraintKind.ActionObligation, 99, 0, 1_000, PlanFactStamp.Applied));
        Assert.Equal(
            PlanSupportVerdict.GreedyFailed,
            PlanSupportReachability.Find(kernel, greedy, 4, 64, out var empty));
        Assert.Empty(empty.Actions);

        // ② 没算完：展开预算 1 次 ⇒ Indeterminate。
        var limited = kernel.CreateStart();
        Assert.True(limited.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.Equal(
            PlanSupportVerdict.Indeterminate,
            PlanSupportReachability.Find(kernel, limited, 4, 1, out _));

        // ③ 上限 0 ⇒ NotChecked。
        Assert.Equal(PlanSupportVerdict.NotChecked, PlanSupportReachability.Find(kernel, limited, 0, 64, out _));
        Assert.Equal(PlanSupportVerdict.NotChecked, PlanSupportReachability.Find(kernel, limited, 4, 0, out _));

        // ④ 动作槽不够（需要 2、只给 1）⇒ Indeterminate。
        var twoNeeded = kernel.CreateStart();
        Assert.True(twoNeeded.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(twoNeeded.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 20_000, 21_000, PlanFactStamp.Applied));
        Assert.Equal(
            PlanSupportVerdict.Indeterminate,
            PlanSupportReachability.Find(kernel, twoNeeded, 1, 64, out _));
    }
    /// <summary>
    /// **效果义务现在真的能判**——不再整项作废成 `Indeterminate`。
    ///
    /// <para>
    /// 阶段评审指出"`EffectObligation` 需要'动作→状态'表"。查证之后：那张表**一直在**
    /// （`BardActionSpec.AppliedStatuses`），缺的是把它接进来。现在
    /// `IPlanningKernel.AppliesStatus` 由诗人内核实现，规划层通过它判覆盖。
    /// </para>
    /// <para>
    /// 判据：域里不可能有的状态 id ⇒ 判出"不行"（`GreedyFailed`），而不是"判不了"
    /// （`Indeterminate`）。两者的处置不同：前者换算法、后者加预算。
    /// </para>
    /// </summary>
    [Fact]
    public void EffectObligationsAreNowJudgeableNotIndeterminate()
    {
        var kernel = new BardPlanningKernel(10_000);

        // 域里不可能有的状态 id ⇒ GreedyFailed（判得出"不行"），不是 Indeterminate（判不了）。
        var impossible = kernel.CreateStart();
        Assert.True(impossible.TryAddObligation(
            PlanConstraintKind.EffectObligation, 999_999, 0, 5_000, PlanFactStamp.Applied));
        Assert.Equal(
            PlanSupportVerdict.GreedyFailed,
            PlanSupportReachability.Find(kernel, impossible, 8, 512, out _));

        // 对照：动作义务同样判得出"不行"，两种义务现在走同一条确定的判据链。
        var actionImpossible = kernel.CreateStart();
        Assert.True(actionImpossible.TryAddObligation(
            PlanConstraintKind.ActionObligation, 999_999, 0, 5_000, PlanFactStamp.Applied));
        Assert.Equal(
            PlanSupportVerdict.GreedyFailed,
            PlanSupportReachability.Find(kernel, actionImpossible, 8, 512, out _));
    }

    /// <summary>
    /// **联合无解时两条义务都还在状态里**，可以逐条渲染成证据。
    ///
    /// <para>检查不许为了让结论好看而改状态。</para>
    /// </summary>
    [Fact]
    public void NoJointSupportPlanLeavesBothObligationsInTheState()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 7, Potency = 100f }], horizonMs: 10_000);
        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 99, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 98, 0, 2_000, PlanFactStamp.Applied));

        Assert.Equal(
            PlanSupportVerdict.GreedyFailed,
            PlanSupportReachability.Find(kernel, state, 4, 64, out var plan));
        Assert.Empty(plan.Actions);

        Assert.Equal(2, state.ObligationCount);
        Assert.Equal(99, state.Obligations[0].Subject);
        Assert.Equal(98, state.Obligations[1].Subject);
        Assert.False(state.Obligations[0].IsSatisfied);
        Assert.False(state.Obligations[1].IsSatisfied);
    }

    /// <summary>
    /// **检查用的域逐条等于 `CandidateActions` 的域。**
    ///
    /// <para>域收紧（8 被 `NeverLegal` 挡掉）之后，义务指向 8 ⇒ 找不到。</para>
    /// </summary>
    [Fact]
    public void DomainIsTheKernelDomain()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 7, Potency = 100f },
                new ToyActionSpec { ActionId = 8, Potency = 100f, NeverLegal = true }
            ],
            horizonMs: 10_000);

        var state = kernel.CreateStart();
        Span<PlanAction> domain = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, domain, out _);
        var ids = new List<int>();
        for (var index = 0; index < count; index++)
            ids.Add(domain[index].ActionId);
        Assert.Contains(7, ids);
        Assert.DoesNotContain(8, ids);

        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 8, 0, 1_000, PlanFactStamp.Applied));

        Assert.Equal(
            PlanSupportVerdict.GreedyFailed,
            PlanSupportReachability.Find(kernel, state, 4, 64, out var plan));
        Assert.Empty(plan.Actions);
        Assert.Empty(plan.CoveredObligations);
    }

    /// <summary>**没有未完成义务 ⇒ `Reachable` 且方案为空。** 不是"不可达"，也不是"没算"。</summary>
    [Fact]
    public void NoOutstandingObligationsIsReachableWithAnEmptyPlan()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 7, Potency = 100f }], horizonMs: 10_000);
        var state = kernel.CreateStart();

        Assert.Equal(
            PlanSupportVerdict.Reachable,
            PlanSupportReachability.Find(kernel, state, 4, 64, out var plan));
        Assert.Empty(plan.Actions);
        Assert.Empty(plan.CoveredObligations);

        // 已满足的义务也不算"未完成"。
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        state.Obligations[0].Satisfy(PlanFactStamp.Applied);
        Assert.Equal(
            PlanSupportVerdict.Reachable,
            PlanSupportReachability.Find(kernel, state, 4, 64, out plan));
        Assert.Empty(plan.Actions);
    }

    /// <summary>**已错过的义务不参与搜索**（它是证据，不是"还欠着"）。</summary>
    [Fact]
    public void MissedObligationsAreNotSearchedFor()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 7, Potency = 100f }], horizonMs: 10_000);
        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));

        state.AdvanceTo(2_000);
        Assert.True(state.MarkMissedObligations() > 0);

        Assert.Equal(
            PlanSupportVerdict.Reachable,
            PlanSupportReachability.Find(kernel, state, 4, 64, out var plan));
        Assert.Empty(plan.Actions);
    }

    /// <summary>
    /// **枚举里没有 `Unreachable`。** 贪心找不到不是"不存在"。
    ///
    /// <para>将来若有人加 `Unreachable`，它会红，逼他同时想清楚"凭什么证明存在性"。</para>
    /// </summary>
    [Fact]
    public void TheVerdictHasNoUnreachableCase()
    {
        var names = Enum.GetNames<PlanSupportVerdict>();
        Assert.Equal(4, names.Length);
        Assert.Contains("NotChecked", names);
        Assert.Contains("Reachable", names);
        Assert.Contains("GreedyFailed", names);
        Assert.Contains("Indeterminate", names);
        Assert.DoesNotContain("Unreachable", names);
    }

    /// <summary>
    /// **域截断被报成 `Indeterminate`。**
    ///
    /// <para>
    /// 评审指出这条曾被我在 `progress.md` 里记成"捕获 ✔"，而他实测**存活**——
    /// 也就是说这个分支当时没有任何测试看着。这条把它补上。
    /// </para>
    /// </summary>
    [Fact]
    public void DomainTruncationIsReported()
    {
        var state = default(PlannerState);
        state.CombatEndMs = 10_000;
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));

        var truncating = new TruncatedDomainKernel();
        Assert.Equal(
            PlanSupportVerdict.Indeterminate,
            PlanSupportReachability.Find(truncating, state, 4, 64, out var plan));
        Assert.Empty(plan.Actions);
    }

    /// <summary>一个总是自报"域被截断"的内核，专门用来走那条分支。</summary>
    private sealed class TruncatedDomainKernel : IPlanningKernel
    {
        public bool IsLegal(in PlannerState state, in PlanAction action, out string? reason)
        {
            reason = null;
            return true;
        }

        public int CandidateActions(in PlannerState state, Span<PlanAction> destination, out bool truncated)
        {
            // 写一条进去，同时**自报截断**——这正是"我没看到全部候选"的形状。
            if (destination.Length > 0)
                destination[0] = PlanAction.Of(7, PlanActionKind.Gcd, PlanTarget.Self);
            truncated = true;
            return destination.Length > 0 ? 1 : 0;
        }

        public bool Apply(in PlannerState state, in PlanAction action, out PlannerState nextState, out long effectiveAtMs)
        {
            nextState = state;
            effectiveAtMs = state.NowMs;
            return false;
        }

        public float RewardOfTransition(in PlannerState before, in PlanAction action, in PlannerState after, long fromMs, long toMs) => 0f;

        public float HorizonScore(in PlannerState state, long horizonMs) => float.NaN;

        public bool IsTerminal(in PlannerState state, long horizonMs) => true;

        public bool AdvanceToNextEvent(in PlannerState state, long horizonMs, out PlannerState nextState, out PlanEventKey atMs)
        {
            nextState = state;
            atMs = default;
            return false;
        }

        public float EstimateTerminalValue(in PlannerState state, long horizonMs) => float.NaN;

        public float EstimateReturnToGo(in PlannerState state, long horizonMs) => float.NaN;
    }

    /// <summary>
    /// **支持检查的结论真的会进 oracle 读数**：`Indeterminate` ⇒ `SupportCheckTruncated`
    /// ⇒ `CapReached` ⇒ `OptimalityProven` 为假。
    ///
    /// <para>
    /// 三格都要，缺一格就分不清"接了"与"改了默认"。
    /// `GreedyFailed` **不**计入截断——那是"算完了没找到"。
    /// </para>
    /// </summary>
    [Fact]
    public void OracleProducesTheSupportTruncationFlag()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 7, Potency = 100f },
                new ToyActionSpec { ActionId = 8, Potency = 100f }
            ],
            horizonMs: 3_000);
        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 8, 0, 1_000, PlanFactStamp.Applied));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // ① 默认（上限 0）：不做检查，不截断。
        var disabled = PlanOracle.Solve(kernel, state, 3_000, PlanOracleLimits.Small, buffer);
        Assert.False(disabled.OracleStatistics.SupportCheckTruncated);

        // ② 上限 1 次展开 ⇒ Indeterminate ⇒ 截断 ⇒ OptimalityProven 假。
        var tiny = PlanOracleLimits.Small with { SupportCheckActions = 4, SupportCheckExpansions = 1 };
        var truncated = PlanOracle.Solve(kernel, state, 3_000, tiny, buffer);
        Assert.True(truncated.OracleStatistics.SupportCheckTruncated);
        Assert.True(truncated.OracleStatistics.CapReached);
        Assert.False(truncated.OptimalityProven);

        // ③ 给足预算 ⇒ 不截断、最优性照旧可证。
        var generous = PlanOracleLimits.Small with { SupportCheckActions = 4, SupportCheckExpansions = 64 };
        var ok = PlanOracle.Solve(kernel, state, 3_000, generous, buffer);
        Assert.False(ok.OracleStatistics.SupportCheckTruncated);
        Assert.True(ok.OptimalityProven);

        // ④ `GreedyFailed`（算完了没找到）**不算截断**。
        var unsatisfiable = kernel.CreateStart();
        Assert.True(unsatisfiable.TryAddObligation(
            PlanConstraintKind.ActionObligation, 99, 0, 1_000, PlanFactStamp.Applied));
        var greedy = PlanOracle.Solve(kernel, unsatisfiable, 3_000, generous, buffer);
        Assert.False(greedy.OracleStatistics.SupportCheckTruncated);
    }
    /// <summary>
    /// **`GreedyFailed` 在 oracle 结果物上可见**（P2 阶段评审 N7 的回归网）。
    ///
    /// <para>
    /// 评审指出：这个检查的返回值曾被 `out _` 丢弃，于是 `GreedyFailed`
    /// （"算完了、这个贪心没找到"）在结果物上**完全不可见**——既不进截断、也不进证据。
    /// 而它与 `Indeterminate` 的处置不同：前者该换算法，后者该加预算。
    /// </para>
    /// <para>
    /// 判据三格：默认上限下检查**真的运行了**（不是 `NotChecked`）；
    /// 找不到方案时是 `GreedyFailed`（不是 `Indeterminate`）；
    /// 而 `GreedyFailed` **不**让 `OptimalityProven` 转假（它不参与最优性证明）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSupportVerdictIsVisibleOnTheOracleResult()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 7, Potency = 100f }], horizonMs: 3_000);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // ① 默认上限：检查必须**真的运行**（评审 N7 的根因就是默认 0 ⇒ 从不运行）。
        var plain = kernel.CreateStart();
        var ran = PlanOracle.Solve(kernel, plain, 3_000, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanSupportVerdict.Reachable, ran.OracleStatistics.SupportVerdict);

        // ② 义务指向域里没有的动作 ⇒ GreedyFailed，且**可见**。
        var unreachable = kernel.CreateStart();
        Assert.True(unreachable.TryAddObligation(
            PlanConstraintKind.ActionObligation, 99, 0, 1_000, PlanFactStamp.Applied));
        var failed = PlanOracle.Solve(kernel, unreachable, 3_000, PlanOracleLimits.Small, buffer);

        Assert.Equal(PlanSupportVerdict.GreedyFailed, failed.OracleStatistics.SupportVerdict);
        // 它**不**让最优性转假：本检查不证明最优。
        Assert.False(failed.OracleStatistics.SupportCheckTruncated);

        // ③ 上限压到 1 次展开 ⇒ Indeterminate（与 GreedyFailed 分开）。
        var tiny = PlanOracleLimits.Small with { SupportCheckExpansions = 1 };
        var indeterminate = PlanOracle.Solve(kernel, unreachable, 3_000, tiny, buffer);
        Assert.Equal(PlanSupportVerdict.Indeterminate, indeterminate.OracleStatistics.SupportVerdict);
        Assert.True(indeterminate.OracleStatistics.SupportCheckTruncated);
    }}
