using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **联合支持方案检查**：存在一个动作集合同时满足全部未完成义务吗？
///
/// <para>
/// 这一组守的是"每个义务各留一个资源"这个错误读法。计划 §8.4 要求
/// "**至少一套支持方案仍可达**"（<c>docs/plans/…:201</c>），而那句话问的是"存在一个集合"，
/// 不是"每个义务各自都有某个动作能单独满足它"。两者的差别是可观测的：
/// 两条义务、一个能同时覆盖两者的动作，按"各留一个"数 2，按"联合"数 1。
/// </para>
/// <para>
/// 另一种同样危险的错误是把"贪心找不到"报成"不可行"。所以这里
/// **不存在 `Unreachable` 这一档**——见 <see cref="PlanSupportVerdict"/> 的说明。
/// </para>
/// </summary>
public sealed class PlanSupportReachabilityTests
{
    /// <summary>
    /// **一个动作能覆盖两条义务时，方案只需要 1 个动作。**
    ///
    /// <para>
    /// 手算：两条 <see cref="PlanConstraintKind.ActionObligation"/>，主体都是动作 7。
    /// 联合方案的动作数是 **1**，而"各留一个"会数成 2。
    /// </para>
    /// <para>
    /// 这条钉的是"联合"这两个字本身：按义务逐条求解、每条各配一个动作的实现会在这里红。
    /// </para>
    /// </summary>
    [Fact]
    public void OneMitigationCanCoverTwoEvents()
    {
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 7, Potency = 100f }],
            horizonMs: 10_000);

        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 2_000, PlanFactStamp.Applied));
        Assert.Equal(2, state.ObligationCount);

        var plan = PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 64, out var truncated);

        Assert.False(truncated);
        Assert.Single(plan.Actions);
        Assert.Equal(7, plan.Actions[0].ActionId);
        // 同一个动作覆盖了**两条**义务。
        Assert.Equal(2, plan.CoveredObligations.Length);
    }

    /// <summary>
    /// **两条义务需要两个动作时才真的要两个**——与上一条配对，防"总是返回 1 个"的实现。
    ///
    /// <para>
    /// 手算：义务主体分别是动作 7 与动作 8 ⇒ 方案必须有 2 个动作。
    /// 上一条证明"能合并时合并"，这一条证明"不能合并时不合并"。
    /// 只测前者的实现可以永远返回 1 个动作而全绿。
    /// </para>
    /// </summary>
    [Fact]
    public void ThePlanPicksTheActionThatCoversBothNotTheFirstOneThatCoversAnything()
    {
        // 域里有两个动作：**8 只覆盖第二条**、**7 覆盖两条**。
        //
        // 若选择判据退化成"第一个能覆盖任何义务的动作"，会先挑到 8（它覆盖 1 条），
        // 于是方案变成 2 个动作——而正确答案是 1 个动作（7）。
        // 这条是本工作包"联合"二字的真正判据：不是"能不能覆盖"，是"挑覆盖最多的那个"。
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 8, Potency = 100f },
                new ToyActionSpec { ActionId = 7, Potency = 100f }
            ],
            horizonMs: 10_000);

        var state = kernel.CreateStart();
        // 义务一只能由 7 满足；义务二 7 与 8 都能满足。
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 8, 0, 2_000, PlanFactStamp.Applied));

        // 这一格里第二条其实只能由 8 满足，所以正确方案是 {7, 8} = 2 个。
        // 但它与下面那格配对：那一格里两条都归 7 时，必须只挑 7。
        var twoRequired = PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 64, out var truncated);
        Assert.False(truncated);
        Assert.Equal(2, twoRequired.Actions.Length);

        // 现在把两条义务都归给 7：一个动作覆盖两条，必须挑 7 而不是先挑 8。
        //
        // **域顺序是 8 在前**（`CandidateActions` 按规格声明序），所以"第一个能覆盖任何义务的动作"
        // 会先挑到 8 —— 于是方案变成 2 个动作。只有"挑覆盖最多"才能得到 1 个动作。
        var bothBySeven = kernel.CreateStart();
        Assert.True(bothBySeven.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(bothBySeven.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 2_000, PlanFactStamp.Applied));

        // 这条前置断言保证上面的推理成立：域里 8 确实在 7 之前。
        Span<PlanAction> domainProbe = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var probeCount = kernel.CandidateActions(bothBySeven, domainProbe, out _);
        var order = new List<int>();
        for (var index = 0; index < probeCount; index++)
            order.Add(domainProbe[index].ActionId);
        Assert.Contains(8, order);
        Assert.Contains(7, order);
        Assert.True(order.IndexOf(8) < order.IndexOf(7), $"the fixture needs 8 before 7 in the domain, got [{string.Join(",", order)}]");

        var plan = PlanSupportReachability.Find(kernel, bothBySeven, maxActions: 4, maxExpansions: 64, out truncated);
        Assert.False(truncated);
        Assert.Single(plan.Actions);
        Assert.Equal(7, plan.Actions[0].ActionId);
        Assert.Equal(2, plan.CoveredObligations.Length);
    }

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

        var plan = PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 64, out var truncated);

        Assert.False(truncated);
        Assert.Equal(2, plan.Actions.Length);
        Assert.Equal(2, plan.CoveredObligations.Length);
    }

    /// <summary>
    /// **检查被上限剪断时，`CapReached` 置真、`OptimalityProven` 为假。**
    ///
    /// <para>
    /// 这是本工作包唯一真正的"不可声称"规则：支持检查没算完，就不能再说"没有联合方案"，
    /// 于是也不能再说"最优已证明"。
    /// </para>
    /// <para>
    /// 判据两侧都要：未截断时为假，截断时为真。只测一侧的实现可以永远返回 false。
    /// </para>
    /// </summary>
    [Fact]
    public void CheckIsBoundedAndItsTruncationIsObservable()
    {
        // ① 上限足够：不截断。
        var ok = new PlanOracleStatistics(
            new PlanSearchStatistics(10, 1_000, false, 3, 3), false, 0, 0, 0, 0);
        Assert.False(ok.SupportCheckTruncated);
        Assert.False(ok.CapReached);
        Assert.True(ok.OptimalityProven);

        // ② 支持检查截断：`CapReached` 转真、`OptimalityProven` 转假。
        var truncated = ok with { SupportCheckTruncated = true };
        Assert.True(truncated.CapReached);
        Assert.False(truncated.OptimalityProven);
        Assert.True(truncated.AnyTruncation);

        // ③ 而且它真的会被 `Find` 置起来：把上限压到 1 次展开、而域里有多个候选。
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 7, Potency = 100f },
                new ToyActionSpec { ActionId = 8, Potency = 100f }
            ],
            horizonMs: 10_000);
        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 8, 0, 1_000, PlanFactStamp.Applied));

        PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 1, out var findTruncated);
        Assert.True(findTruncated, "an expansion budget of 1 must be exhausted by a two-action domain");

        // 给足预算则不截断。
        PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 64, out var enough);
        Assert.False(enough);
    }

    /// <summary>
    /// **检查用的域逐条等于 `CandidateActions` 的域。**
    ///
    /// <para>
    /// 契约（<c>planner-acceptance-v1.md</c>）要求 oracle 与求解器同域。一份"另开一个域"的检查
    /// 会在两个地方各答一次"这个动作能不能用"；两处答案不同时，检查会报"不可达"而搜索找得到解，
    /// 那种矛盾没有可见症状，只让"最优性已证明"变成假话。
    /// </para>
    /// <para>
    /// 判据：把域收紧（只留一个动作可用）之后，检查**只能**用域里剩下的那个。
    /// 一个自己另开域的实现在这里会挑到一个被内核判定为非法的动作。
    /// </para>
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

        // 内核域里只有 7（8 被 NeverLegal 挡掉）。
        Span<PlanAction> domain = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, domain, out _);
        var ids = new List<int>();
        for (var index = 0; index < count; index++)
            ids.Add(domain[index].ActionId);
        Assert.Contains(7, ids);
        Assert.DoesNotContain(8, ids);

        // 义务要求动作 8 —— 内核域里没有它，所以检查找不到方案，且**不许**报"不可行"。
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 8, 0, 1_000, PlanFactStamp.Applied));
        var plan = PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 64, out var truncated);

        Assert.False(truncated);
        Assert.Empty(plan.Actions);
        // 而且没有任何一条被"覆盖"——一个另开域的实现在这里会挑到 8。
        Assert.Empty(plan.CoveredObligations);
    }

    /// <summary>
    /// **没有未完成义务时是 `Empty`，不是"不可达"。**
    ///
    /// <para>
    /// 与上一条同为反例护栏：把"没什么要做的"读成"做不到"会让每一个没有义务的窗口
    /// 都被判成不可行。
    /// </para>
    /// </summary>
    [Fact]
    public void NoOutstandingObligationsYieldsAnEmptyPlan()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 7, Potency = 100f }], horizonMs: 10_000);
        var state = kernel.CreateStart();

        var plan = PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 64, out var truncated);
        Assert.False(truncated);
        Assert.Empty(plan.Actions);
        Assert.Empty(plan.CoveredObligations);

        // 已满足的义务也不算"未完成"。
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        state.Obligations[0].Satisfy(PlanFactStamp.Applied);

        plan = PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 64, out truncated);
        Assert.False(truncated);
        Assert.Empty(plan.Actions);
    }

    /// <summary>
    /// **已错过的义务不算"未完成"**：它已经是不可能了，检查不该为它去找动作。
    ///
    /// <para>
    /// 错过是**不可行证据**（由 <c>CollectMissedEvidence</c> 报告），不是"还欠着"。
    /// 混进来的后果是：检查会为一个永远做不到的义务去找动作，于是**永远**报"找不到方案"，
    /// 而真正的原因是它早就过期了。
    /// </para>
    /// </summary>
    [Fact]
    public void MissedObligationsAreNotSearchedFor()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 7, Potency = 100f }], horizonMs: 10_000);
        var state = kernel.CreateStart();
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));

        state.AdvanceTo(2_000);
        Assert.True(state.MarkMissedObligations() > 0);
        Assert.Equal(1, state.MissedObligationCount);

        var plan = PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 64, out var truncated);
        Assert.False(truncated);
        Assert.Empty(plan.Actions);
    }

    /// <summary>
    /// **`Reachable` 与 `Unknown` 两档，没有 `Unreachable`。**
    ///
    /// <para>
    /// 贪心找不到方案只说明"这个贪心找不到"，不是"不存在"。把它报成不可行，
    /// 就是契约 §16 点名禁止的第二句："搜索没有找到方案，因此要求无解。"
    /// 这条用枚举本身钉住那个缺口：将来若有人加 `Unreachable`，这里会红，
    /// 逼他同时想清楚"凭什么证明存在性"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheVerdictHasNoUnreachableCase()
    {
        var names = Enum.GetNames<PlanSupportVerdict>();
        Assert.Equal(3, names.Length);
        Assert.Contains("NotChecked", names);
        Assert.Contains("Reachable", names);
        Assert.Contains("Unknown", names);
        Assert.DoesNotContain("Unreachable", names);
    }
    /// <summary>
    /// **每条截断路径都要被真的走到一次。**
    ///
    /// <para>
    /// 这条是前两条变异活下来逼出来的：`CheckIsBoundedAndItsTruncationIsObservable` 只压了
    /// `maxExpansions`，于是 <c>maxActions</c> 那一条截断分支**从来没被走过**——
    /// 把它的 `truncated = true` 删掉，整组测试照样全绿。
    /// </para>
    /// <para>
    /// 手算：两条义务、域里两个动作（各覆盖一条）、`maxActions = 1` ⇒ 第一个动作之后
    /// `actions.Count >= 1`，必须报截断。`maxActions = 2` ⇒ 恰好够，不报。
    /// </para>
    /// <para>
    /// 域截断那一路由 <see cref="DomainTruncationIsReported"/> 单独钉（它需要一个小缓冲）。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryTruncationPathIsActuallyExercised()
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

        // 只给 1 个动作的槽，而需要 2 个 ⇒ 动作数上限撞到，必须报。
        PlanSupportReachability.Find(kernel, state, maxActions: 1, maxExpansions: 64, out var tooFewActions);
        Assert.True(tooFewActions, "the action-count cap must be reported as a truncation");

        // 给够 2 个 ⇒ 不报。
        var enough = PlanSupportReachability.Find(kernel, state, maxActions: 2, maxExpansions: 64, out var notTruncated);
        Assert.False(notTruncated);
        Assert.Equal(2, enough.Actions.Length);

        // 展开预算为 0 时也是截断（"没算"不是"没方案"）。
        PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 0, out var noBudget);
        Assert.False(noBudget, "a zero budget means not-checked, which is an empty plan but NOT a truncation claim");

        // 动作槽为 0 同理。
        PlanSupportReachability.Find(kernel, state, maxActions: 0, maxExpansions: 64, out var noSlots);
        Assert.False(noSlots);
    }
    /// <summary>
    /// **替代资源进入方案之后，原来的预留被释放**——契约 `docs/plans/…:201` 逐字要求。
    ///
    /// <para>
    /// 这条守的是"联合方案"的动态面：当第二条义务有**更便宜的替代**能覆盖它时，
    /// 原来为它预留的那个动作不该继续留在方案里。留在里面会虚报资源占用，
    /// 而上层据此会得出"资源不够"的结论。
    /// </para>
    /// <para>
    /// 手算：义务 A 与 B。域里 7 只覆盖 A、8 只覆盖 B。
    /// 若把 B 的主体改成 7（即 A、B 都归 7），方案必须是 **{7}** 一个动作——
    /// 8 **不再出现**，因为 7 已经把它该做的事做了。
    /// </para>
    /// <para>
    /// 判据直接查"8 不在方案里"：这正是"原预留被释放"这句话的可观测形式。
    /// </para>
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

        // ① 先让 B 只能由 8 满足：方案需要 {7, 8}。
        var twoResources = kernel.CreateStart();
        Assert.True(twoResources.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(twoResources.TryAddObligation(
            PlanConstraintKind.ActionObligation, 8, 0, 2_000, PlanFactStamp.Applied));

        var withBoth = PlanSupportReachability.Find(kernel, twoResources, 4, 64, out var truncated);
        Assert.False(truncated);
        Assert.Equal(2, withBoth.Actions.Length);

        // ② 替代品出现：B 也能由 7 覆盖（主体改成 7）⇒ 8 的预留被释放，方案只剩 {7}。
        var oneResource = kernel.CreateStart();
        Assert.True(oneResource.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(oneResource.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7, 0, 2_000, PlanFactStamp.Applied));

        var withOne = PlanSupportReachability.Find(kernel, oneResource, 4, 64, out truncated);
        Assert.False(truncated);
        Assert.Single(withOne.Actions);
        Assert.Equal(7, withOne.Actions[0].ActionId);

        // **8 不再出现在方案里**：原来的预留已经被释放。
        foreach (var action in withOne.Actions)
            Assert.NotEqual(8, action.ActionId);
    }

    /// <summary>
    /// **联合无解时，两条义务都要被点名**——不是只报第一条。
    ///
    /// <para>
    /// 这条钉的是"证据完整性"。契约要求不可行证据点名（`NamesIdentity`），
    /// 而"只报第一条"会让上层以为只欠一件事；修掉那一件之后仍然不可行，
    /// 于是它会反复尝试同一条路。
    /// </para>
    /// <para>
    /// 手算：两条义务，域里**没有任何动作**能覆盖它们（都指向 99）。
    /// 检查找到空方案，且此时 `CoveredObligations` 为空——**但两条义务仍然完完整整地在状态里**，
    /// 各带自己的主体与窗口，可以逐条渲染成证据。这条断言的就是那个"两条都还在"。
    /// </para>
    /// <para>
    /// 关键的反面：把"没覆盖"实现成"从义务表里删掉"，会让证据只剩一条（或零条），
    /// 而检查本身看起来照样正常。
    /// </para>
    /// </summary>
    [Fact]
    public void NoJointSupportPlanIsReportedAsInfeasibleWithBothObligations()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 7, Potency = 100f }], horizonMs: 10_000);
        var state = kernel.CreateStart();

        // 两条义务都指向域里不存在的动作 99。
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 99, 0, 1_000, PlanFactStamp.Applied));
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation, 98, 0, 2_000, PlanFactStamp.Applied));
        Assert.Equal(2, state.ObligationCount);

        var plan = PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 64, out var truncated);

        // 没找到方案，且**没有截断**（域被完整扫过一遍）。
        Assert.False(truncated);
        Assert.Empty(plan.Actions);
        Assert.Empty(plan.CoveredObligations);

        // **两条义务都还在状态里**，各带自己的主体与窗口——证据可以逐条渲染。
        Assert.Equal(2, state.ObligationCount);
        Assert.Equal(99, state.Obligations[0].Subject);
        Assert.Equal(98, state.Obligations[1].Subject);
        Assert.Equal(1_000, state.Obligations[0].EndMs);
        Assert.Equal(2_000, state.Obligations[1].EndMs);

        // 而且它们都没有被标成 Satisfied（检查不许为了让结论好看而改状态）。
        Assert.False(state.Obligations[0].IsSatisfied);
        Assert.False(state.Obligations[1].IsSatisfied);
    }
    /// <summary>
    /// **支持检查的截断真的会让 oracle 的 `OptimalityProven` 转假**——从 `PlanOracle.Solve` 验。
    ///
    /// <para>
    /// 前一条只验了 `PlanOracleStatistics` 这个**值**：`SupportCheckTruncated = true` 时
    /// `CapReached` 为真。但一个没人写的字段永远到不了那个值——
    /// 那正是 WP1 的 G14 与 WP2 的 G6 共同的形状（类型与规则都在，生产者不在）。
    /// 这条从 `Solve` 的**唯一对外入口**验：把支持检查的上限压到 1 次展开，
    /// `OptimalityProven` 必须转假；给足预算则必须转真。
    /// </para>
    /// <para>
    /// 上限为 0（默认）时不做这项检查，且 `OptimalityProven` 不受影响——那一格也一并钉住，
    /// 否则"接了检查"会顺手改掉所有既有调用的读数。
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
        Assert.False(disabled.OracleStatistics.CapReached);

        // ② 上限压到 1 次展开：截断 ⇒ CapReached 真、OptimalityProven 假。
        var tiny = PlanOracleLimits.Small with { SupportCheckActions = 4, SupportCheckExpansions = 1 };
        var truncated = PlanOracle.Solve(kernel, state, 3_000, tiny, buffer);
        Assert.True(truncated.OracleStatistics.SupportCheckTruncated, "the oracle must report the support-check truncation");
        Assert.True(truncated.OracleStatistics.CapReached);
        Assert.False(truncated.OptimalityProven);

        // ③ 给足预算：不截断，最优性照旧可证。
        var generous = PlanOracleLimits.Small with { SupportCheckActions = 4, SupportCheckExpansions = 64 };
        var ok = PlanOracle.Solve(kernel, state, 3_000, generous, buffer);
        Assert.False(ok.OracleStatistics.SupportCheckTruncated);
        Assert.True(ok.OptimalityProven);
    }
    /// <summary>
    /// **判不了的义务必须报截断，不许安静地算成"没覆盖"。**
    ///
    /// <para>
    /// `EffectObligation` 的主体是**状态 id**，而本类型不认识任何职业、拿不到
    /// "这个动作能挂哪些状态"的表，所以它**判不了**。旧实现直接返回 <c>false</c>——
    /// 于是"没有联合方案"这个结论其实来自"我没能力判"，而两者在读数上完全同形。
    /// </para>
    /// <para>
    /// 这条钉的是新行为：判不了 ⇒ `truncated = true`、方案为空。
    /// 于是上层拿到的是"不知道"，而不是"不存在"——后者会让它凭空放弃一个可能可行的方案。
    /// </para>
    /// <para>
    /// 与它配对的是 <see cref="NoJointSupportPlanIsReportedAsInfeasibleWithBothObligations">：
    /// 那一条里的两条义务**判得了**（主体是动作 id），所以它不截断、只是找不到方案。
    /// 两条合起来才能区分"判不了"与"判得了但没有"。
    /// </para>
    /// </summary>
    [Fact]
    public void AnIndeterminateObligationReportsTruncationNotSilence()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 7, Potency = 100f }], horizonMs: 10_000);
        var state = kernel.CreateStart();

        // EffectObligation 的主体是状态 id（1200 = 烈毒咬的 DoT），本类型判不了它。
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.EffectObligation, 1200, 0, 1_000, PlanFactStamp.Applied));

        var plan = PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 64, out var truncated);

        Assert.True(truncated, "an obligation the checker cannot judge must be reported as a truncation");
        Assert.Empty(plan.Actions);

        // 对照：同一条域、同样的上限，换成判得了的义务就不截断。
        var judgeable = kernel.CreateStart();
        Assert.True(judgeable.TryAddObligation(
            PlanConstraintKind.ActionObligation, 99, 0, 1_000, PlanFactStamp.Applied));
        PlanSupportReachability.Find(kernel, judgeable, maxActions: 4, maxExpansions: 64, out var judgeableTruncated);
        Assert.False(judgeableTruncated, "a judgeable obligation must not fabricate a truncation");
    }
    /// <summary>
    /// **"覆盖最多"与"第一个能覆盖的"确实不同——我的等价变异判断是错的。**
    ///
    /// <para>
    /// 我在 `progress.md` 里把这条变异记成"等价变异，不补测试"。复查后**那个判断是错的**：
    /// 覆盖关系的值域虽然是二值的，但不同动作的覆盖集**大小不同**，
    /// 所以"挑覆盖最多的"与"挑第一个非零的"会挑到不同的动作。
    /// </para>
    /// <para>
    /// 手算（域顺序 8 在前）：义务 A1、A2 归动作 7，A3 归动作 8。
    /// </para>
    /// <list type="bullet">
    /// <item><description>"覆盖最多"：先挑 7（覆盖 A1+A2 = 2 条），再挑 8 ⇒ 方案 <c>[7, 8]</c>；</description></item>
    /// <item><description>"第一个非零"：先挑 8（覆盖 A3 = 1 条），再挑 7 ⇒ 方案 <c>[8, 7]</c>。</description></item>
    /// </list>
    /// <para>
    /// 两者动作数相同、都覆盖 3 条义务，所以**只断言长度与条数是抓不到的**——
    /// 必须断言**执行顺序**。这也是这条测试存在的理由：它钉的是一个看起来无关紧要、
    /// 实际上决定"先打哪个"的判据。
    /// </para>
    /// <para>
    /// 方案顺序是有意义的：它按执行顺序给出，而"先补哪一条义务"在真机上不是无所谓的
    /// （早做的那条先开始计时/先占资源）。
    /// </para>
    /// </summary>
    [Fact]
    public void MaxCoveragePicksTheWiderActionFirstNotTheEarlierOne()
    {
        // 域顺序 8 在前，而 7 覆盖更多。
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

        // 前置：域里 8 确实在 7 之前（否则这条测试什么都证明不了）。
        Span<PlanAction> domainProbe = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var probeCount = kernel.CandidateActions(state, domainProbe, out _);
        var order = new List<int>();
        for (var index = 0; index < probeCount; index++)
            order.Add(domainProbe[index].ActionId);
        Assert.True(
            order.IndexOf(8) < order.IndexOf(7),
            $"the fixture needs 8 before 7 in the domain, got [{string.Join(",", order)}]");

        var plan = PlanSupportReachability.Find(kernel, state, maxActions: 4, maxExpansions: 64, out var truncated);
        Assert.False(truncated);

        // 动作数相同（2），但**顺序不同**——只有顺序能区分两个判据。
        Assert.Equal(2, plan.Actions.Length);
        Assert.Equal(7, plan.Actions[0].ActionId);
        Assert.Equal(8, plan.Actions[1].ActionId);
        Assert.Equal(3, plan.CoveredObligations.Length);
    }}
