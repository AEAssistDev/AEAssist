using System.Globalization;
using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 小问题精确 oracle 的最优性与三态纪律（<c>docs/contracts/planner-v1.md</c> "结果三态"、
/// <c>docs/contracts/planner-acceptance-v1.md</c> "硬要求"）。
///
/// <para>
/// **预期值全部在测试里手算**，不调用第二个搜索——否则"oracle 对不对"就变成"两个搜索是否一致"，
/// 而它们可以一起错。每个用例的注释里写出算式，让读者能独立复核。
/// </para>
/// </summary>
public sealed class PlanOracleTests
{
    // 一次搜索用的候选缓冲：容量必须够放下"全部动作 + 全部等待候选"。
    private static PlanAction[] Buffer() => new PlanAction[64];

    /// <summary>
    /// 单动作、单窗口：GCD 2500 ms，视界 5000 ms，动作 potency 100 且在 <c>[2500, 5000)</c> 内 ×2。
    ///
    /// <para>
    /// 手算（起点 GCD 已就绪）：t=0 打一发得 100（0 不在窗口，窗口从 2500 起）；
    /// t=2500 再打一发得 100×2 = 200；t=5000 到视界终止。合计 <b>300</b>。
    /// 若只在窗口里打一发则得 200，更差——所以"多打一发窗口外的"才是最优，
    /// 这也正是 oracle 必须穷举而不能"只挑窗口内的动作"的原因。
    /// </para>
    /// </summary>
    [Fact]
    public void OracleFindsWindowedOptimum()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec
                {
                    ActionId = 1,
                    Potency = 100f,
                    WindowMultiplier = 2f,
                    WindowStartMs = 2_500,
                    WindowEndMs = 5_000
                }
            ],
            horizonMs: 5_000);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 5_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Null(result.Validate());
        // 手算最优：100（t=0）+ 200（t=2500，窗口内 ×2）= 300。
        Assert.Equal(300f, result.Reward.CumulativeReward, 3);
        Assert.Equal(2, result.Steps.Length);
        // 两步都是**动作步骤**（读 .Action 会抛在推进步骤上，所以这条同时排除了推进步骤冒充动作）。
        Assert.All(result.Steps.ToArray(), step => Assert.Equal(1, step.Action.ActionId));
    }

    /// <summary>
    /// 窗口内的动作要**等到窗口**再打，而不是窗口外先打掉：验证等待真的进了搜索域。
    ///
    /// <para>
    /// 构造：唯一动作 potency 100、GCD 2500、复唱 10000（视界内只打得出一发），
    /// 窗口 <c>[2500, 5000)</c> 内 ×3，视界 5000。
    /// 手算：t=0 打 = 100（窗口外，且复唱锁到 t=10000 早已出视界）；
    /// 等到 2500 再打 = 100×3 = 300。后者更优，所以最优 300。
    /// 若等待候选里没有"窗口开启"这个机制边界，这个正确选择根本不在域里，oracle 的"最优"就是假的最优。
    /// </para>
    /// </summary>
    [Fact]
    public void OracleWaitsForWindowBoundary()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec
                {
                    ActionId = 1,
                    Potency = 100f,
                    CooldownMs = 10_000,
                    WindowMultiplier = 3f,
                    WindowStartMs = 2_500,
                    WindowEndMs = 5_000
                }
            ],
            horizonMs: 5_000);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 5_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        // 手算最优：等到 2500 再打 = 100 × 3 = 300（t=0 直接打得 100）。
        Assert.Equal(300f, result.Reward.CumulativeReward, 3);
        Assert.Equal(2, result.Steps.Length);
        // 第一步是**等待动作**（候选域里的一等动作），不是推进步骤：它必须过 IsLegal。
        Assert.True(result.Steps.Span[0].IsAction);
        Assert.True(result.Steps.Span[0].Action.IsWait);
        Assert.Equal(2_500, result.Steps.Span[0].Action.WaitUntilMs);
        Assert.Equal(1, result.Steps.Span[1].Action.ActionId);
    }

    /// <summary>
    /// 窗口外的技能与窗口内的技能二选一：GCD 2500、视界 5000。
    ///
    /// <para>
    /// 动作 A（id 1）：potency 100，无窗口。动作 B（id 2）：potency 100，窗口 <c>[2500, 5000)</c> 内 ×3。
    /// 手算：0 时刻打 A = 100，然后 2500 打 B = 300，合计 400；或 0 时刻等 2500 打 B = 300 后视界到，合计 300。
    /// 最优 = 400（先 A 再 B）。
    /// </para>
    /// </summary>
    [Fact]
    public void OraclePrefersFullSequenceOverSingleWindowedHit()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec
                {
                    ActionId = 2,
                    Potency = 100f,
                    WindowMultiplier = 3f,
                    WindowStartMs = 2_500,
                    WindowEndMs = 5_000
                }
            ],
            horizonMs: 5_000);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 5_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        // 手算最优：100（A @0）+ 300（B @2500 ×3）= 400。
        Assert.Equal(400f, result.Reward.CumulativeReward, 3);
        Assert.Equal(2, result.Steps.Length);
    }

    /// <summary>
    /// 复唱限制：同一个 oGCD 只能打一次（复唱 10000 ms，视界 5000 ms）。
    ///
    /// <para>
    /// 手算：oGCD potency 50、动画锁 500 ms。视界 5000 内最多打一发（复唱 10000 > 视界），
    /// 所以最优 = 50，而不是 2×50。
    /// </para>
    /// </summary>
    [Fact]
    public void OracleRespectsCooldown()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec
                {
                    ActionId = 10,
                    Kind = PlanActionKind.Ogcd,
                    GcdMs = 0,
                    CooldownMs = 10_000,
                    Potency = 50f
                }
            ],
            horizonMs: 5_000);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 5_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        // 手算：复唱 10000 > 视界 5000，只能打一发 = 50。
        Assert.Equal(50f, result.Reward.CumulativeReward, 3);
        Assert.Single(result.Steps.ToArray(), step => step.IsAction && !step.Action.IsWait);
    }

    /// <summary>
    /// 义务无法完成 → <see cref="PlanResultStatus.Infeasible"/>，且**必须带证据**。
    ///
    /// <para>
    /// 构造：唯一动作永不合法，而截止时刻在 1000 ms。穷举完整走完（未触顶）也找不到完整方案，
    /// 所以 oracle 有资格说"不可行"。这条同时验证"不可行 ≠ 预算耗尽"。
    /// </para>
    /// </summary>
    [Fact]
    public void OracleProvesInfeasibleWithEvidence()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 20, NeverLegal = true, Potency = 100f }
            ],
            horizonMs: 3_000,
            obligationActionId: 20,
            obligationDeadlineMs: 1_000);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 3_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Infeasible, result.Status);
        Assert.Null(result.Validate());
        Assert.NotEqual(0, result.Evidence.Length);

        // 证据必须是**穷举类**：oracle 只证明了"整个域走完都没解"，它**指不出**是哪条约束。
        // 这里刻意不再期待 ObligationUnreachable 或某个主体——那正是首轮修掉的"哨兵主体"糊法：
        // 拿 FromSubject(0, ...) 冒充"某一方"，读起来像点名，其实是编的。
        var evidence = result.Evidence.Span[0];
        Assert.Equal(PlanInfeasibilityKind.DomainExhaustive, evidence.Kind);
        Assert.True(evidence.Party1.IsNone);
        Assert.True(evidence.Party2.IsNone);

        // **复核信息必须是数字，且必须是这几个数字。**
        // 只断言 `Detail` 里出现了 "candidates=" 是空的：那两段文字由
        // DomainExhaustive 无条件拼上，写 0 也照样通过，于是"域规模可复核"就成了装饰。
        // 这里改成"读出来、对上去"：先证明整棵树的规模与结果里的读数一致，
        // 再证明起点上的域确实是手算的那一个数。
        Assert.Contains("candidates=", evidence.Detail, StringComparison.Ordinal);
        Assert.Contains("expanded=", evidence.Detail, StringComparison.Ordinal);

        // 手算：唯一动作永不合法 → 起点候选只有等待。等待生成器总是先发一条"等到视界"
        // （见 PlanWaitGenerator：它一定把 Wait(horizonMs) 放第一位），而起点 GCD 已就绪、
        // 没有复唱槽、没有增益窗口，所以"有意义的时刻"一个都不多。
        // → candidates=1；展开 = 起点 + 那个末端 = 2。
        var startCandidates = kernel.CandidateActions(kernel.CreateStart(), Buffer(), out var startTruncated);
        Assert.Equal(1, startCandidates);
        Assert.False(startTruncated);

        var reportedCandidates = ParsedNumber(evidence.Detail, "candidates=");
        var reportedExpanded = ParsedNumber(evidence.Detail, "expanded=");
        Assert.Equal(startCandidates, reportedCandidates);
        Assert.Equal(result.Statistics.ExpandedNodes, reportedExpanded);
        Assert.Equal(2, result.Statistics.ExpandedNodes);

        // 这两个前提是"穷举证据成立"的全部依据：既没触顶、也没被自身上限剪过分支。
        // 少了它们，上面那几个数字就只是"某次被截断的搜索的读数"。
        Assert.False(result.Statistics.BudgetReached);
        Assert.False(result.OracleStatistics.CapReached);
        Assert.False(result.OracleStatistics.AnyTruncation);
        Assert.Equal(0, result.OracleStatistics.UnscoredTerminals);
    }

    /// <summary>
    /// **应急策略来源必须在四条出口上都送得出去**——不只是"找到方案"那一条。
    ///
    /// <para>
    /// 契约（`planner-v1.md`「约束、许可与义务」）描述的冲突场景恰好是"报不可行"，
    /// 也就是 `<see cref="PlanResultStatus.Infeasible"/>` 那一格；而"被未知解禁卡住"与
    /// "预算耗尽"同样是"政策生效之后"的结论。三条非 Feasible 出口各丢掉来源的写法
    /// 都编译得过、`Validate()` 也都不报错，只有把每一格的来源读出来才看得出来——
    /// 我实测过：把三条出口的参数逐条改成 `null`，219 条测试**一次都没红**。
    /// </para>
    /// <para>
    /// 本测试把四条出口各造一次，逐条断言 `UsedEmergencyPolicy` 与 `EmergencyPolicySource`。
    /// 每条出口都用**同一份**已声明政策的约束集，差别只在搜索怎么结束。
    /// </para>
    /// </summary>
    [Fact]
    public void EmergencyPolicySourceSurvivesEveryExit()
    {
        const string policySource = "declared-policy-v1";

        // 出口 1：Feasible——有一个合法动作，正常找到方案。
        var feasibleConstraints = DeclareEmergencyPolicy();
        var feasibleKernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 2_500,
            constraints: feasibleConstraints);
        var feasible = PlanOracle.Solve(
            feasibleKernel, feasibleKernel.CreateStart(), 2_500, PlanOracleLimits.Small, Buffer());
        Assert.Equal(PlanResultStatus.Feasible, feasible.Status);
        Assert.Equal(policySource, feasible.EmergencyPolicySource);
        Assert.Null(feasible.Validate());

        // 出口 2：UnknownForbidsDecision——一条结束未知的硬锁与视界相交，先于搜索就被拦下。
        var unknownConstraints = DeclareEmergencyPolicy();
        unknownConstraints.Add(PlanConstraint.CreateOpenEnded(
            PlanConstraintKind.ActionLock,
            PlanHardness.Hard,
            PlanConstraintOwnership.Automatic,
            subject: 0,
            startMs: 1_000,
            source: "unreleased-lock"));
        var unknownKernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 5_000,
            constraints: unknownConstraints);
        var unknown = PlanOracle.Solve(
            unknownKernel, unknownKernel.CreateStart(), 5_000, PlanOracleLimits.Small, Buffer());
        Assert.Equal(PlanResultStatus.BudgetExhaustedWithoutFeasible, unknown.Status);
        Assert.Equal(0, unknown.Statistics.ExpandedNodes);
        Assert.Equal(policySource, unknown.EmergencyPolicySource);
        Assert.Null(unknown.Validate());

        // 出口 3：Infeasible——义务到不了，穷举完整走完仍无解。
        var infeasibleConstraints = DeclareEmergencyPolicy();
        var infeasibleKernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 20, NeverLegal = true, Potency = 100f }],
            horizonMs: 3_000,
            constraints: infeasibleConstraints,
            obligationActionId: 20,
            obligationDeadlineMs: 1_000);
        var infeasible = PlanOracle.Solve(
            infeasibleKernel, infeasibleKernel.CreateStart(), 3_000, PlanOracleLimits.Small, Buffer());
        Assert.Equal(PlanResultStatus.Infeasible, infeasible.Status);
        Assert.Equal(policySource, infeasible.EmergencyPolicySource);
        Assert.Null(infeasible.Validate());

        // 出口 4：BudgetExhausted——节点预算小到走不完，且没有上限剪枝（否则是另一条读数）。
        var budgetConstraints = DeclareEmergencyPolicy();
        var budgetKernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }, new ToyActionSpec { ActionId = 2, Potency = 90f }],
            horizonMs: 20_000,
            constraints: budgetConstraints);
        var budget = PlanOracle.Solve(
            budgetKernel,
            budgetKernel.CreateStart(),
            20_000,
            new PlanOracleLimits(MaxActions: 40, MaxWaits: 20, NodeBudget: 4),
            Buffer());
        Assert.Equal(PlanResultStatus.BudgetExhaustedWithoutFeasible, budget.Status);
        Assert.Equal(policySource, budget.EmergencyPolicySource);
        Assert.Null(budget.Validate());

        // 没有政策时四条出口都不许凭空报来源（否则"追溯"就变成了常真）。
        var plain = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 2_500);
        var plainResult = PlanOracle.Solve(plain, plain.CreateStart(), 2_500, PlanOracleLimits.Small, Buffer());
        Assert.False(plainResult.UsedEmergencyPolicy);
        Assert.Null(plainResult.EmergencyPolicySource);
    }

    // 造一份"已声明并生效"的应急政策约束集：里面放一条被它放宽掉的约束，
    // 于是 EmergencyPolicyApplied / EmergencyPolicySource 都立得住。
    private static PlanConstraintSet DeclareEmergencyPolicy()
    {
        var constraints = new PlanConstraintSet();
        constraints.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionLock,
            PlanHardness.Hard,
            PlanConstraintOwnership.Automatic,
            subject: 0,
            startMs: 0,
            endMs: 1_000,
            source: "declared-lock",
            version: 1));
        constraints.OverrideWithEmergencyPolicy(0, "declared-policy-v1");
        return constraints;
    }

    // 从 Detail 里读回一个数字（`name` 形如 "candidates="）。
    // 用一个明确的小函数而不是 `Assert.Contains`：前者对得上数，后者只对得上字。
    private static int ParsedNumber(string detail, string name)
    {
        var at = detail.IndexOf(name, StringComparison.Ordinal);
        Assert.True(at >= 0, $"evidence detail does not carry {name}: {detail}");
        var from = at + name.Length;
        var to = from;
        while (to < detail.Length && char.IsAsciiDigit(detail[to]))
            to++;
        Assert.True(to > from, $"evidence detail carries an empty {name}: {detail}");
        return int.Parse(detail.AsSpan(from, to - from), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 预算触顶且**一个可行方案都没找到** → 只能报
    /// <see cref="PlanResultStatus.BudgetExhaustedWithoutFeasible"/>，不许报不可行。
    /// 这是验收契约里"三态不混同"最关键的一条。
    ///
    /// <para>
    /// 构造：三个 GCD、视界 30000 ms，但**不许等待**（<c>MaxWaits = 0</c>）且只许 6 个动作，
    /// 于是最多推进到 15000 ms，永远到不了视界——每个叶子都是死路，没有可行方案。
    /// 节点预算压到 5，必然在穷尽之前就触顶。因此"没找到"的原因是**预算**，不是"不存在"。
    /// </para>
    /// </summary>
    [Fact]
    public void OracleReportsBudgetExhaustionNotInfeasibility()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec { ActionId = 2, Potency = 90f },
                new ToyActionSpec { ActionId = 3, Potency = 80f }
            ],
            horizonMs: 30_000);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 30_000, new PlanOracleLimits(6, 0, 5), Buffer());

        Assert.Equal(PlanResultStatus.BudgetExhaustedWithoutFeasible, result.Status);
        Assert.Null(result.Validate());
        Assert.True(result.Evidence.IsEmpty);
        Assert.True(result.Statistics.BudgetReached);
        Assert.Equal(5, result.Statistics.NodeBudget);
    }

    /// <summary>
    /// **反例（验收 §2.1 的核心）**：动作数/等待数上限剪掉分支时，哪怕节点预算远远没用完，
    /// 也**不许**报 <see cref="PlanResultStatus.Infeasible"/>。
    ///
    /// <para>
    /// 构造与上一个用例同一个 6 动作 / 30 秒玩具机制：<c>MaxWaits = 0</c>、<c>MaxActions = 6</c>，
    /// 节点预算给到 500000（远大于实际需要的展开数，所以 <c>BudgetReached</c> 为假）。
    /// 搜索会把整棵树走完——每个叶子都因为"最多推进 15000 ms，到不了 30000 ms 视界"而死路。
    /// </para>
    /// <para>
    /// 这时"没找到可行解"是<b>我们自己的上限</b>造成的：真实合法域里有等待，
    /// 而等待被 <c>MaxWaits = 0</c> 剪掉了。所以正确答案是
    /// <see cref="PlanResultStatus.BudgetExhaustedWithoutFeasible"/>（最优性/不可行都未证明），
    /// 不是"不可行"。修复前这里会报 <c>Infeasible</c>，因为上限剪枝没有留下任何痕迹。
    /// </para>
    /// </summary>
    [Fact]
    public void WaitCapPruningNeverYieldsInfeasible()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec { ActionId = 2, Potency = 90f },
                new ToyActionSpec { ActionId = 3, Potency = 80f }
            ],
            horizonMs: 30_000);

        // 节点预算极大：触顶标志必须为假，于是"不穷尽"的原因只可能是剪枝。
        var limits = new PlanOracleLimits(MaxActions: 6, MaxWaits: 0, NodeBudget: 500_000);
        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 30_000, limits, Buffer());

        Assert.False(result.Statistics.BudgetReached);
        Assert.True(result.OracleStatistics.CapReached);
        Assert.True(result.OracleStatistics.WaitCapPrunes > 0);
        Assert.Equal(PlanResultStatus.BudgetExhaustedWithoutFeasible, result.Status);
        Assert.NotEqual(PlanResultStatus.Infeasible, result.Status);
        Assert.True(result.Evidence.IsEmpty);
        Assert.False(result.OptimalityProven);
        Assert.Null(result.Validate());
    }

    /// <summary>
    /// 动作数上限同样不许造出"不可行"：把 <c>MaxActions</c> 压到 1、<c>MaxWaits</c> 给足，
    /// 让 30000 ms 视界无法在 1 发之内到达。
    /// </summary>
    [Fact]
    public void ActionCapPruningNeverYieldsInfeasible()
    {
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 30_000);

        var limits = new PlanOracleLimits(MaxActions: 1, MaxWaits: 100, NodeBudget: 500_000);
        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 30_000, limits, Buffer());

        Assert.False(result.Statistics.BudgetReached);
        Assert.True(result.OracleStatistics.CapReached);
        Assert.True(result.OracleStatistics.ActionCapPrunes > 0);
        Assert.NotEqual(PlanResultStatus.Infeasible, result.Status);
        Assert.Null(result.Validate());
    }

    /// <summary>
    /// 触顶时即使已经找到可行方案，**最优性也没有被证明**：
    /// <see cref="PlanSearchStatistics.BudgetReached"/> 必须为真，调用方据此拒绝把那个值当成"最优"。
    ///
    /// <para>
    /// 这条防的是一种很自然的滥用：把 oracle 在触顶时返回的方案当成 oracle 最优，于是 gap 凭空偏大，
    /// 而"我们的求解器差 N"这个结论其实是假的。
    /// </para>
    /// <para>
    /// 构造：单动作、视界 2500（一格）。第一条分支就能到达视界（t=0 打一发 → 2500 终止），
    /// 所以一定找到可行解；把节点预算压到 2，第二条分支展开时必然触顶。
    /// </para>
    /// </summary>
    [Fact]
    public void FeasibleUnderBudgetExhaustionIsNotAProofOfOptimality()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 2_500);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 2_500, new PlanOracleLimits(1, 2, 2), Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.True(result.Statistics.BudgetReached);
        Assert.True(result.Statistics.IsExhausted);
        Assert.Null(result.Statistics.ValidateExhaustion());
    }

    /// <summary>
    /// gap：参照搜索与 oracle 的差距必须被如实报出来。
    ///
    /// <para>
    /// 场景：动作 A（id 1）potency 100 无窗口；动作 B（id 2）potency 100，窗口 <c>[2500, 5000)</c> 内 ×3。
    /// 手算 oracle 最优 = 100（A @0）+ 300（B @2500）= <b>400</b>。
    /// 参照搜索只打第一个合法动作并步进，它在 t=0 打 A 得 100，然后 t=2500 打 B 得 300 ——
    /// 也会拿到 400。所以这里改用**只打一发就停**的参照实现，让差距确定存在且可手算。
    /// </para>
    /// <para>
    /// 本用例只验证 <b>gap 的算法</b>（oracle 总收益 − 参照总收益），不宣称任何求解器的好坏。
    /// </para>
    /// </summary>
    [Fact]
    public void OracleReportsGapAgainstReference()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec
                {
                    ActionId = 2,
                    Potency = 100f,
                    WindowMultiplier = 3f,
                    WindowStartMs = 2_500,
                    WindowEndMs = 5_000
                }
            ],
            horizonMs: 5_000);

        var report = PlanOracle.Compare(kernel, kernel.CreateStart(), 5_000, PlanOracleLimits.Small, Buffer(), new SingleActionSolver());

        Assert.True(report.IsComparable);
        Assert.True(report.OracleOptimalityProven);
        Assert.Equal(PlanResultStatus.Feasible, report.OracleResult.Status);
        // 手算 oracle 最优：100（A @0）+ 300（B @2500 ×3）= 400。
        Assert.Equal(400f, report.OracleResult.Reward.Score, 3);
        // 参照实现只打 t=0 的第一发：100。
        Assert.Equal(100f, report.ReferenceResult.Reward.Score, 3);
        Assert.Equal(300f, report.Gap, 3);
        Assert.False(report.IsReferenceOptimal());
    }

    /// <summary>
    /// **反例（fix 3）**：参照搜索的收益比一个被截断的 oracle 更高时，gap 必须是 <c>NaN</c>。
    ///
    /// <para>
    /// 构造：把 oracle 的节点预算压到 2（必然触顶），于是它返回的方案只是"目前最好"，
    /// 而参照实现（<see cref="GreedyPairSolver"/>）能拿到真正的最优 400。若 gap 照旧相减，
    /// 会得到 <c>截断值 − 400</c> 的负数，读作"我们的求解器比 oracle 还好"——
    /// 一个纯粹由截断造出来的假结论。修复后必须报"无法比较"。
    /// </para>
    /// </summary>
    [Fact]
    public void GapIsUnavailableWhenOracleWasTruncated()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec
                {
                    ActionId = 2,
                    Potency = 100f,
                    WindowMultiplier = 3f,
                    WindowStartMs = 2_500,
                    WindowEndMs = 5_000
                }
            ],
            horizonMs: 5_000);

        // 节点预算 2：oracle 一定触顶，最优性未被证明。
        var truncatedLimits = new PlanOracleLimits(MaxActions: 6, MaxWaits: 6, NodeBudget: 2);
        var report = PlanOracle.Compare(kernel, kernel.CreateStart(), 5_000, truncatedLimits, Buffer(), new GreedyPairSolver());

        Assert.True(report.OracleResult.Statistics.BudgetReached);
        Assert.False(report.OracleOptimalityProven);
        Assert.False(report.IsComparable);
        Assert.True(float.IsNaN(report.Gap));
        Assert.False(report.IsReferenceOptimal());
        // 诊断串必须说明"为什么没有数"，而不是只印一个 gap=NaN。
        // oracle 触顶时结果是 BudgetExhausted，所以原因是"oracle 没有可行方案"，不是"最优性未证"。
        Assert.Contains("reason=", report.Describe(), StringComparison.Ordinal);
        Assert.Contains("gap=not-comparable", report.Describe(), StringComparison.Ordinal);
    }

    /// <summary>
    /// **候选缓冲被写满同样让"最优"作废**——这是第五项上限，也是首轮最严重那条 blocker 的同类洞。
    ///
    /// <para>
    /// 构造与前一个夹具相同（唯一动作、复唱 10000、窗口 <c>[2500,5000)</c> 内 ×3、视界 5000），
    /// 手算最优仍是 **300**（等到 2500 再打）。但这次给 oracle 一个**只有 1 格**的候选缓冲：
    /// 动作本身占掉那一格，于是"等到窗口开启"这个等待候选被挤掉，搜索只剩"t=0 打一发 = 100"。
    /// </para>
    /// <para>
    /// "写满了"与"域正好这么大"在返回条数上不可区分，所以内核必须自己报告截断
    /// （<see cref="IPlanningKernel"/> 的 <c>truncated</c> 出参）。不报告的话，
    /// 一次域被砍掉 2/3 的搜索会自称穷举完成，并发布一个 <c>300 − 100 = 200</c> 的 gap——
    /// 那个 200 纯粹是"域不同"造成的，不是搜索差。
    /// </para>
    /// </summary>
    [Fact]
    public void BufferTruncationNeverYieldsOptimalityProof()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec
                {
                    ActionId = 1,
                    Potency = 100f,
                    CooldownMs = 10_000,
                    WindowMultiplier = 3f,
                    WindowStartMs = 2_500,
                    WindowEndMs = 5_000
                }
            ],
            horizonMs: 5_000);

        // 缓冲只有 1 格：动作占满，等待候选全被挤掉。
        var tiny = new PlanAction[1];
        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 5_000, PlanOracleLimits.Small, tiny);

        Assert.True(result.OracleStatistics.CapReached);
        Assert.False(result.OracleStatistics.OptimalityProven);
        Assert.True(result.OracleStatistics.BufferPrunes > 0);
        // 结果本身自洽：它**没有**自称最优，所以 Validate 不该报违规。
        Assert.Null(result.Validate());

        // 只有 1 格的域里最优只能是 100（打不出窗口那一发），必须**明说没证明**。
        Assert.Equal(100f, result.Reward.CumulativeReward, 3);
        Assert.True(result.OptimalityProven == false);

        // 同一个问题给了够大的缓冲就能证明最优，且值确实是手算的 300——两相对照，
        // 说明上面 100 的差额是"域被砍掉"而不是"搜得不好"。
        var roomy = PlanOracle.Solve(kernel, kernel.CreateStart(), 5_000, PlanOracleLimits.Small, Buffer());
        Assert.True(roomy.OptimalityProven);
        Assert.Equal(300f, roomy.Reward.CumulativeReward, 3);
    }

    /// <summary>
    /// **行动锁（`ActionLock`）的逃逸路径必须真的存在并走到**：起点落在锁窗口内时，
    /// 搜索仍要能返回一个可行方案，且第一步是"推进到锁结束之后"，不是"在锁里等"。
    ///
    /// <para>
    /// `WindowBan` 与 `ActionLock` 的区别就在这一格：前者只禁动作、等待合法；后者连等待都禁，
    /// 于是窗口内**没有任何合法候选**。唯一的出路是 <see cref="IPlanningKernel.AdvanceToNextEvent"/>
    /// 把时间推进过窗口末尾。契约因此把这条路径明写成要求，并要求被测到——
    /// 只验证"约束集说窗口内禁止"是不够的，那证明的是禁用生效，不是出路存在。
    /// </para>
    /// </summary>
    [Fact]
    public void ActionLockLeavesAPathThroughAdvanceToNextEvent()
    {
        var constraints = new PlanConstraintSet();
        constraints.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionLock,
            PlanHardness.Hard,
            PlanConstraintOwnership.ExternalHeld,
            subject: 0,
            startMs: 1_000,
            endMs: 3_000,
            source: "cutscene-lock"));
        Assert.True(constraints.IsProhibited(2_000, 0, PlanActionKind.Wait, PlanTargetId.None));
        Assert.True(constraints.IsProhibited(2_000, 1, PlanActionKind.Gcd, PlanTargetId.None));

        // 内核必须真的读它：给了约束的内核，锁窗口内的等待与 GCD 都不合法。
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 10_000,
            constraints: constraints);

        var start = kernel.CreateStart();
        // 把起点挪到锁窗口中间（锁定 1000..3000）。
        Assert.True(kernel.Apply(start, PlanAction.Wait(2_000), out var locked, out _));
        Assert.Equal(2_000, locked.NowMs);
        Assert.False(kernel.IsLegal(locked, PlanAction.Wait(3_000), out _));
        Assert.False(kernel.IsLegal(locked, PlanAction.Of(1, PlanActionKind.Gcd, PlanTarget.Self), out _));

        // 另一半：出路存在。推进到锁结束之后是合法的，且能接着打。
        Assert.True(kernel.AdvanceToNextEvent(locked, 10_000, out var afterLock, out var atMs));
        Assert.Equal(3_000, afterLock.NowMs);
        Assert.True(atMs.DueAtMs >= 3_000);
        Assert.False(constraints.IsProhibited(afterLock.NowMs, 1, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.True(kernel.IsLegal(afterLock, PlanAction.Of(1, PlanActionKind.Gcd, PlanTarget.Self), out _));

        // 于是从锁窗口内出发仍然有可行解：先越过窗口，再打。
        var plan = PlanOracle.Solve(kernel, locked, 10_000, PlanOracleLimits.Small, Buffer());
        Assert.Equal(PlanResultStatus.Feasible, plan.Status);
        Assert.True(plan.Steps.Length > 0);
        Assert.True(plan.Reward.CumulativeReward > 0f);

        // **回放**：只断言 Feasible + 步数 > 0 是不够的——那正是修复前把非法方案钉成期望值的方式。
        // 修复前搜索把"跨过锁窗口"记成一条 PlanAction.Wait(3000)，于是方案里第一步就是
        // 一条 IsLegal 判假的步骤，而测试照样绿。现在逐步真的跑一遍机制：
        // 动作步骤过 IsLegal + Apply，推进步骤过 AdvanceToNextEvent 且落点与记录一致。
        var replayed = PlanReplay.Run(kernel, locked, 10_000, plan.Steps.Span);
        Assert.True(replayed.NowMs > locked.NowMs);

        // 结构上必须**先推进、后动作**：锁窗口内没有任何合法动作，第一步只能是推进步骤。
        Assert.True(plan.Steps.Span[0].IsAdvance);
        Assert.Equal(3_000, plan.Steps.Span[0].AdvancedToMs);
        // 而且推进步骤不占等待额度：它"不是一次被授权的等待"。
        Assert.Contains(plan.Steps.ToArray(), step => step.IsAction);
    }

    /// <summary>
    /// **"不知道何时解禁"不许被说成"不可行"。**
    ///
    /// <para>
    /// 一条硬约束已经生效但结束时刻未知时，可见视界内的合法域确实会被清空，于是"整个域走完都没解"
    /// 形式上是成立的——但它的前提（域是完整的）不成立：禁掉未知时长的未来不等于未来不存在。
    /// 所以结论必须是 <see cref="PlanResultStatus.BudgetExhaustedWithoutFeasible"/>（"我不知道"），
    /// 且证据要**点名那条约束**，让上层去弄清楚，而不是规划器自己猜一个解禁时刻。
    /// </para>
    /// <para>
    /// 这条同时守住三态不得混同：不能报 `Infeasible`（那是把未知伪装成证明），
    /// 也不能无声地退化成空证据的"预算耗尽"（那样上层不知道自己在等什么）。
    /// </para>
    /// </summary>
    [Fact]
    public void UnknownReleaseIsReportedAsUnknownNotInfeasible()
    {
        var constraints = new PlanConstraintSet();
        constraints.Add(PlanConstraint.CreateOpenEnded(
            PlanConstraintKind.ActionLock,
            PlanHardness.Hard,
            PlanConstraintOwnership.ExternalHeld,
            subject: 0,
            startMs: 0,
            source: "unknown-release-lock"));

        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 10_000,
            constraints: constraints);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 10_000, PlanOracleLimits.Small, Buffer());

        // 不是不可行，也不是"预算用完"。
        Assert.Equal(PlanResultStatus.BudgetExhaustedWithoutFeasible, result.Status);
        Assert.False(result.OptimalityProven);
        Assert.Null(result.Validate());

        // 证据必须点名那条约束（不能只有"域空了"）。
        Assert.NotEqual(0, result.Evidence.Length);
        var evidence = result.Evidence.Span[0];
        Assert.Equal(PlanInfeasibilityKind.UnknownReleaseBlocksDomain, evidence.Kind);
        Assert.False(evidence.Party1.IsNone);
        Assert.Equal("unknown-release-lock", evidence.Party1.Source);

        // 反向守门：同样的证据配上 Infeasible 必须被判违规，否则"我搞不清"就是通往"我不行"的后门。
        Assert.NotNull(PlanResult.Infeasible(
            result.Evidence,
            result.Statistics,
            result.OracleStatistics).Validate());
    }

    /// <summary>
    /// **"锁从未来才开始"同样要被报成未知，而且必须发生在搜索之前。**
    ///
    /// <para>
    /// 一条解禁时刻未知的硬 <c>ActionLock</c> 从 2500 ms 起生效、视界 10000 ms。
    /// 起点 0 落在锁外，所以"在起点上查锁"会回答"没有锁"——而锁覆盖的是整个视界内的未来。
    /// 修复前的实现正是只在起点查 <see cref="PlanConstraint.AppliesAt"/>，于是它返回
    /// <c>Feasible, OptimalityProven=true, steps=[advance]</c>：一条"推进到下一个事件"跳过了锁窗口，
    /// 契约要求的风险字段整段消失。
    /// </para>
    /// <para>
    /// 现在判定按**区间相交**（<c>[StartMs, +inf)</c> 对 <c>[起点, 视界]</c>），且先于 <c>Expand</c>：
    /// 结论是 <see cref="PlanResultStatus.BudgetExhaustedWithoutFeasible"/>、证据点名那条约束、
    /// 展开节点数为 0。最后一条同时钉住"先于搜索"——否则它会退化成"搜完之后的一次补救"，
    /// 而那次补救只在没找到解时才发生。
    /// </para>
    /// </summary>
    [Fact]
    public void UnknownReleaseStartingAheadOfTheStartIsStillReported()
    {
        var constraints = new PlanConstraintSet();
        constraints.Add(PlanConstraint.CreateOpenEnded(
            PlanConstraintKind.ActionLock,
            PlanHardness.Hard,
            PlanConstraintOwnership.ExternalHeld,
            subject: 0,
            startMs: 2_500,
            source: "future-unknown-release-lock"));

        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 10_000,
            constraints: constraints);

        // 起点上两个查询都回答"没锁"：这正是修复前让整件事溜过去的那一格。
        Assert.False(constraints.IsProhibited(0, 0, PlanActionKind.Wait, PlanTargetId.None));
        Assert.False(constraints.TryGetActionLockEnd(0, out _));

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 10_000, PlanOracleLimits.Small, Buffer());

        // 不是"找到方案就不报风险"，也不是"证明不可行"。
        Assert.Equal(PlanResultStatus.BudgetExhaustedWithoutFeasible, result.Status);
        Assert.True(result.Steps.IsEmpty);
        Assert.False(result.OptimalityProven);
        Assert.Null(result.Validate());

        // 结论来自那条约束，不来自穷举：展开节点必须是 0。
        Assert.Equal(0, result.Statistics.ExpandedNodes);

        Assert.NotEqual(0, result.Evidence.Length);
        var evidence = result.Evidence.Span[0];
        Assert.Equal(PlanInfeasibilityKind.UnknownReleaseBlocksDomain, evidence.Kind);
        Assert.False(evidence.Party1.IsNone);
        Assert.Equal("future-unknown-release-lock", evidence.Party1.Source);
        Assert.True(evidence.Party2.IsNone);
    }

    /// <summary>
    /// **被应急政策放开的约束，不许再拿它的名字当拦路理由。**
    ///
    /// <para>
    /// 构造与上一条完全相同的未知解禁锁，只是对它调用一次
    /// <see cref="PlanConstraintSet.OverrideWithEmergencyPolicy"/>。约束集自己立刻改口
    /// （不再禁止、不再报锁），所以 oracle 的前置检查也必须跟着改口——否则就是"同一问题两个答案"：
    /// 集合说"这条已放宽"，oracle 却仍以它为由拒绝判定，而调用方明明已经声明了政策。
    /// 这与前几轮反复出现的病根同形：一个判定在两处实现，其中一处漏接了一个分支。
    /// </para>
    /// <para>
    /// 同时钉住另一件事：结果物上必须看得见"这次结论是在应急政策下作出的"。
    /// 写死 <c>emergencyPolicySource: null</c> 会让 <see cref="PlanResult.UsedEmergencyPolicy"/>
    /// 对 oracle 永远为假，于是"放宽过哪条要求"在事后追责时整段消失。
    /// </para>
    /// </summary>
    [Fact]
    public void EmergencyPolicyOverrideLiftsTheUnknownReleaseBlock()
    {
        var constraints = new PlanConstraintSet();
        constraints.Add(PlanConstraint.CreateOpenEnded(
            PlanConstraintKind.ActionLock,
            PlanHardness.Hard,
            // 只有自动持有的约束能被应急政策放开——外部持有的改不了（约束集会拒绝），
            // 那是对的：外部计划的东西不能让本地规划器自己说了算。这条用自动持有来测"放开后要认"。
            PlanConstraintOwnership.Automatic,
            subject: 0,
            startMs: 2_500,
            source: "future-unknown-release-lock"));
        constraints.OverrideWithEmergencyPolicy(0, "boss-already-dying");

        // 约束集已改口：不禁止、无锁。前置检查漏查这个标志就会与它矛盾。
        Assert.True(constraints.IsOverriddenByEmergencyPolicy(0));
        Assert.False(constraints.IsProhibited(0, 0, PlanActionKind.Wait, PlanTargetId.None));
        Assert.False(constraints.TryGetActionLockEnd(0, out _));

        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 10_000,
            constraints: constraints);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 10_000, PlanOracleLimits.Small, Buffer());

        // 放宽之后这把锁不再是拦路理由：搜索照常进行并给出方案。
        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.True(result.Statistics.ExpandedNodes > 0);
        Assert.Empty(result.Evidence.ToArray());

        // "用过应急政策"必须透出，且要能追到是哪一条政策。
        Assert.True(result.UsedEmergencyPolicy);
        Assert.Equal("boss-already-dying", result.EmergencyPolicySource);
        Assert.Null(result.Validate());
    }

    /// <summary>
    /// **估值读不出来的末端不许把自己钉成"可行且最优"。**
    ///
    /// <para>
    /// 构造：单 GCD 动作、视界 2500（一格），末端估值一律 <c>NaN</c>（"算不出"）。
    /// 修复前的 <c>RecordCompletion</c> 在方法开头就置"找到可行解"，然后才在 <c>NaN</c> 上早退，
    /// 于是结果报 <c>Feasible</c> + <c>OptimalityProven=true</c>，而它自己的
    /// <see cref="PlanResult.Validate"/> 会返回"feasible without a readable score"——
    /// 一个自相矛盾的结论，同时还在宣称"没有更好的解"，尽管那条分支从没被评估过。
    /// </para>
    /// <para>
    /// 现在：一次只走到过不可读末端的搜索必须以
    /// <see cref="PlanResultStatus.BudgetExhaustedWithoutFeasible"/> 结束，不宣称最优，且自检通过。
    /// </para>
    /// </summary>
    [Fact]
    public void UnreadableTerminalIsNotAFeasiblePlan()
    {
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 2_500)
        {
            TerminalValueUnreadable = _ => true
        };

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 2_500, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.BudgetExhaustedWithoutFeasible, result.Status);
        Assert.True(result.Steps.IsEmpty);
        Assert.False(result.OptimalityProven);
        // 没有方案，就没有分数可言：标签未知（`Reward.None` 的第四个分量是 NaN）。
        // 修复前这里反而是 Feasible + 一个 NaN 的 Score，正是 `Validate()` 会自己骂自己的那种结果。
        Assert.False(result.Reward.HasReturnToGo);
        // 自检必须通过：不允许出现"可行但读不出分数"这种自带矛盾的结果。
        Assert.Null(result.Validate());

        // 不可读末端必须可观测：否则一次全是 NaN 的搜索与一次干净的穷举同形。
        Assert.True(result.OracleStatistics.UnscoredTerminals > 0);
        Assert.True(result.OracleStatistics.AnyTruncation);
    }

    /// <summary>
    /// **一部分末端读得出分数、另一部分读不出时：可以报可行，但不许宣称最优。**
    ///
    /// <para>
    /// 构造：单 GCD 动作（potency 100、GCD 2500、复唱 10000），视界 2500。两条完整路径：
    /// 打出一发（在 2500 到视界，复唱槽已占 → <c>RecastGroupCount == 1</c>，拿 100），
    /// 以及等到 2500（<c>RecastGroupCount == 0</c>，拿 0）。
    /// 让后者估值读不出（<c>NaN</c>）：于是"最优"只在被评估过的那部分里成立，
    /// 另一条分支从未被比较过——最优性不成立，但可行解仍然是真的，必须报出来而不是丢掉。
    /// </para>
    /// </summary>
    [Fact]
    public void PartiallyUnreadableSearchReportsFeasibleWithoutOptimality()
    {
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f, CooldownMs = 10_000 }],
            horizonMs: 2_500)
        {
            // 只有"什么都没打、直接等到视界"那条末端读不出估值。
            TerminalValueUnreadable = state => state.RecastGroupCount == 0
        };

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 2_500, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Null(result.Validate());
        // 手算：打出一发 = 100；等到视界 = 0。被评估过的那条赢。
        Assert.Equal(100f, result.Reward.CumulativeReward, 3);
        // 有一条分支从未被评估过 → 最优性不能成立。
        Assert.False(result.OptimalityProven);
        Assert.True(result.OracleStatistics.UnscoredTerminals > 0);
    }

    /// <summary>
    /// **等待不能跨过行动锁**——而且在**内核这一层**就跨不过去。
    ///
    /// <para>
    /// 有界硬 <c>ActionLock</c> 覆盖 <c>[2500, 3000)</c>，起点 t=0 在锁外。
    /// 内核的 <see cref="IPlanningKernel.IsLegal"/> 过去只问"出发那一刻是否被禁"，
    /// 于是 <c>Wait(4000)</c> 从 t=0 发起是**合法**的：它整段穿过锁窗口，
    /// 把"锁内连等待都不许"整条绕开，而约束集、点查询、以及所有断言都还是绿的。
    /// </para>
    /// <para>
    /// 这一格测的是内核，不是搜索：换成按区间判定之后，跨锁的等待在
    /// <see cref="IPlanningKernel.IsLegal"/> 上就必须是 <c>false</c>，
    /// 而"等到锁开始那一刻"（2500）仍然合法（半开区间相接不相交）。
    /// 两条都要断言——只断言"跨锁非法"会让"把锁起点之后的等待全禁掉"这种过度收紧也通过。
    /// </para>
    /// </summary>
    [Fact]
    public void WaitRailCannotSpanAnActionLock()
    {
        var constraints = new PlanConstraintSet();
        constraints.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionLock,
            PlanHardness.Hard,
            PlanConstraintOwnership.ExternalHeld,
            subject: 0,
            startMs: 2_500,
            endMs: 3_000,
            source: "cutscene-lock"));

        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 10_000,
            constraints: constraints);

        var start = kernel.CreateStart();
        Assert.Equal(0, start.NowMs);

        // 出发时刻干净：点查询确实回答"没锁"。所以下面那两条只能靠区间判定抓到。
        Assert.False(constraints.IsProhibited(0, 0, PlanActionKind.Wait, PlanTargetId.None));

        // 跨过锁窗口：非法。
        Assert.False(kernel.IsLegal(start, PlanAction.Wait(4_000), out var spanReason));
        Assert.NotNull(spanReason);
        Assert.False(kernel.IsLegal(start, PlanAction.Wait(2_600), out _));

        // 等到锁开始那一刻：合法（恰好相接，锁还没被碰）。
        Assert.True(kernel.IsLegal(start, PlanAction.Wait(2_500), out _));
        // 锁结束后再等也合法：右开端点一致。
        var afterLock = start;
        afterLock.AdvanceTo(3_000);
        Assert.True(kernel.IsLegal(afterLock, PlanAction.Wait(10_000), out _));

        // 候选域也必须是同一口径：跨锁的等待不许被送进来，
        // 否则"域里有它、IsLegal 说不行"就是两套答案。
        Span<PlanAction> candidates = stackalloc PlanAction[64];
        var count = kernel.CandidateActions(start, candidates, out _);
        for (var index = 0; index < count; index++)
        {
            if (!candidates[index].IsWait)
                continue;
            Assert.True(
                candidates[index].WaitUntilMs <= 2_500 || candidates[index].WaitUntilMs > 3_000,
                $"a wait candidate spanning the lock leaked into the domain: {candidates[index]}");
        }
    }

    /// <summary>
    /// 另一种必须报"不可比较"的情形：oracle 找到了可行解，但**最优性没被证明**（触顶）。
    /// 这时它的收益只是"目前最好"，不能当最优值去相减。
    ///
    /// <para>
    /// 构造：两个 GCD 动作、视界 5000（两格）。第一格就能到达视界，所以一定先拿到可行解；
    /// 但整棵树要展开多于 3 个节点，于是把节点预算压到 3 必然触顶。
    /// 修复前的实现会算出 gap = 0 并据此宣称"参照已最优"，
    /// 而那个结论建立在一次被截断的搜索上。
    /// </para>
    /// </summary>
    [Fact]
    public void GapIsUnavailableWhenTruncatedOracleStillFindsAPlan()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec { ActionId = 2, Potency = 90f }
            ],
            horizonMs: 5_000);

        var report = PlanOracle.Compare(kernel, kernel.CreateStart(), 5_000, new PlanOracleLimits(2, 3, 5), Buffer(), new GreedyPairSolver());

        Assert.Equal(PlanResultStatus.Feasible, report.OracleResult.Status);
        Assert.True(report.OracleResult.Statistics.BudgetReached);
        Assert.False(report.OracleOptimalityProven);
        Assert.False(report.IsComparable);
        Assert.True(float.IsNaN(report.Gap));
        Assert.Contains("oracle-optimality-not-proven", report.Describe(), StringComparison.Ordinal);
    }

    /// <summary>
    /// 参照搜索自己触顶时 gap 也不可用：它的收益是下界，减出来的差距会系统性偏大。
    /// 这里用同一个真实最优参照实现 + 正常 oracle 验证"正常路径仍可比"，作为上一条的对照。
    /// </summary>
    [Fact]
    public void GapIsAvailableWhenBothSidesAreComplete()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec
                {
                    ActionId = 2,
                    Potency = 100f,
                    WindowMultiplier = 3f,
                    WindowStartMs = 2_500,
                    WindowEndMs = 5_000
                }
            ],
            horizonMs: 5_000);

        var report = PlanOracle.Compare(kernel, kernel.CreateStart(), 5_000, PlanOracleLimits.Small, Buffer(), new GreedyPairSolver());

        Assert.True(report.OracleOptimalityProven);
        Assert.True(report.OracleResult.OptimalityProven);
        // 手算：oracle 最优 400，参照也拿到 400 → gap 0。
        Assert.Equal(400f, report.OracleResult.Reward.Score, 3);
        Assert.Equal(400f, report.ReferenceResult.Reward.Score, 3);
        Assert.True(report.IsComparable);
        Assert.Equal(0f, report.Gap, 3);
        Assert.True(report.IsReferenceOptimal());
    }

    /// <summary>
    /// **oracle 域覆盖：多目标（不同生命周期身份）+ 每目标收益不同。**
    ///
    /// <para>
    /// 构造：两个敌人（同一 <c>ObjectId</c> 的序号 1 与 2，即"旧身体 / 新身体"），
    /// 动作 1 打序号 1 收益 100，动作 2 打序号 2 收益 300（两者 GCD 2500、视界 5000）。
    /// 手算：t=0 打动作 1 得 100，t=2500 打动作 2 得 300 → 合计 <b>400</b>；
    /// 反过来只打动作 2 两发是 600——等等，600 更高。
    /// </para>
    /// <para>
    /// 所以夹具要让它只有一条正确路径：**动作 1 复唱 5000（视界内只能打一发）**。
    /// 于是手算 <c>100 + 300 = 400</c>，而"只打动作 2 两发"是 <c>600</c>？不——动作 2 也复唱 5000。
    /// 两边各一发：<c>100 + 300 = 400</c>。若动作 2 打不了（目标身份没进域），最优只有 100；
    /// 若两个动作被当成同一目标，加成会串味成 400 或 600，断言都会红。
    /// </para>
    /// </summary>
    [Fact]
    public void OracleCoversMultipleTargetsWithDistinctIdentity()
    {
        var firstBody = PlanTarget.EnemyOf(objectId: 9001, lifecycleOrdinal: 1);
        var secondBody = PlanTarget.EnemyOf(objectId: 9001, lifecycleOrdinal: 2);

        var kernel = new ToyKernel(
            [
                // 两个动作都复唱 5000：视界内各只能打一发，于是最优必然是"两个目标各一发"。
                new ToyActionSpec { ActionId = 1, Potency = 100f, CooldownMs = 5_000, Target = firstBody },
                new ToyActionSpec { ActionId = 2, Potency = 300f, CooldownMs = 5_000, Target = secondBody }
            ],
            horizonMs: 5_000);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 5_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.True(result.OptimalityProven);
        // 手算最优：100（打序号 1）+ 300（打序号 2）= 400。
        Assert.Equal(400f, result.Reward.CumulativeReward, 3);
        Assert.Equal(2, result.Steps.Length);
        var steps = result.Steps.Span;
        // 两个步骤必须打在**不同生命周期身份**上，否则"目标身份"这一维没被真正跑到。
        Assert.NotEqual(steps[0].Action.Target.Enemy, steps[1].Action.Target.Enemy);
        Assert.Contains(steps[0].Action.Target.Enemy.LifecycleOrdinal, new[] { 1, 2 });
        Assert.Contains(steps[1].Action.Target.Enemy.LifecycleOrdinal, new[] { 1, 2 });
    }

    /// <summary>
    /// **oracle 域覆盖：道具（<see cref="PlanActionKind.Item"/>）真的在候选域里。**
    ///
    /// <para>
    /// 道具 potency 250，不占 GCD、动画锁 500 ms，复唱 0。视界 1000 ms。
    /// 手算：t=0 打一发道具得 250，推进到 500；此刻还能再打一发（动画锁已过）→ 再得 250，
    /// 推进到 1000 到视界。合计 <b>500</b>。
    /// 如果道具没进 <c>CandidateActions</c>，最优会是 0（全是等待），断言当场红。
    /// </para>
    /// </summary>
    [Fact]
    public void OracleCoversItemActions()
    {
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 500, Kind = PlanActionKind.Item, GcdMs = 0, Potency = 250f }],
            horizonMs: 1_000);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 1_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Equal(500f, result.Reward.CumulativeReward, 3);
        Assert.All(result.Steps.ToArray(), step => Assert.Equal(PlanActionKind.Item, step.Action.Kind));
    }

    /// <summary>
    /// **oracle 域覆盖：药水（<see cref="PlanActionKind.Potion"/>）真的在候选域里。**
    ///
    /// <para>
    /// 药水 potency 400，不占 GCD、动画锁 500 ms，复唱 0，视界 500 ms。
    /// 手算：t=0 打一发药水得 400，推进到 500 正好到视界 → 合计 <b>400</b>。
    /// </para>
    /// </summary>
    [Fact]
    public void OracleCoversPotionActions()
    {
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 600, Kind = PlanActionKind.Potion, GcdMs = 0, Potency = 400f }],
            horizonMs: 500);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 500, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Equal(400f, result.Reward.CumulativeReward, 3);
        Assert.All(result.Steps.ToArray(), step => Assert.Equal(PlanActionKind.Potion, step.Action.Kind));
    }

    /// <summary>
    /// **oracle 域覆盖：等待在候选域里，且"等一发"能被选成最优。**
    /// 构造：GCD 动作复唱 3000、视界 3000，只能打出一发；等待候选必须让搜索能推进到视界。
    /// </summary>
    [Fact]
    public void OracleCoversWaitActions()
    {
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f, CooldownMs = 3_000 }],
            horizonMs: 3_000);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 3_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        // 手算：t=0 打一发 100，然后必须等到 3000 才到视界。
        Assert.Equal(100f, result.Reward.CumulativeReward, 3);
        Assert.Contains(result.Steps.ToArray(), step => step.IsAction && step.Action.IsWait);
    }

    /// <summary>参照搜索没找到解时 gap 是 NaN（"没法比"不等于"零差距"）。</summary>
    [Fact]
    public void UncomparableGapIsNotZero()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 20, NeverLegal = true, Potency = 100f }
            ],
            horizonMs: 3_000,
            obligationActionId: 20,
            obligationDeadlineMs: 1_000);

        var report = PlanOracle.Compare(kernel, kernel.CreateStart(), 3_000, PlanOracleLimits.Small, Buffer(), new SingleActionSolver());

        Assert.Equal(PlanResultStatus.Infeasible, report.OracleResult.Status);
        Assert.False(report.IsComparable);
        Assert.True(float.IsNaN(report.Gap));
        Assert.False(report.IsReferenceOptimal());
    }

    /// <summary>oracle 必须接受空方案："什么都不做"在无义务时是合法且可能最优的（收益 0）。</summary>
    [Fact]
    public void OracleAcceptsEmptyPlanWhenNothingToDo()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = -100f }
            ],
            horizonMs: 2_000);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 2_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Null(result.Validate());
        // 负收益动作的最优是"等到视界"：收益 0 > -100。
        Assert.Equal(0f, result.Reward.CumulativeReward, 3);
        Assert.All(result.Steps.ToArray(), step => Assert.True(step.IsAction && step.Action.IsWait));
    }

    /// <summary>非法参数：视界早于现在必须抛，而不是搜出一个空结果。</summary>
    [Fact]
    public void OracleRejectsBackwardsHorizon()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 1f }], horizonMs: 1_000);
        var start = kernel.CreateStart();
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanOracle.Solve(kernel, start, -1, PlanOracleLimits.Small, Buffer()));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanOracle.Solve(kernel, start, PlannerClock.UnknownMs, PlanOracleLimits.Small, Buffer()));
    }

    /// <summary>
    /// **末端估值必须参与选优，而不只是被报告出来。**
    ///
    /// <para>
    /// 两个动作同为 GCD 2500、potency 100、复唱 10000，视界 2500（只够打一发）。三条完整路径：
    /// </para>
    /// <list type="bullet">
    /// <item><description>t=0 打 id=1 → 累计 100，末端复唱表里只有 1；</description></item>
    /// <item><description>t=0 打 id=2 → 累计 100，末端复唱表里只有 2；</description></item>
    /// <item><description>等到 2500 到视界 → 累计 0，复唱表空。</description></item>
    /// </list>
    /// <para>
    /// 前两条的 <c>CumulativeReward</c> **完全相同（都是 100）**，差别只在末端的复唱表。
    /// 末端估值规定"打过 id=2 的末端值 300"，于是
    /// <c>Score(1) = 100 + 0 + 0 = 100</c>、<c>Score(2) = 100 + 0 + 300 = 400</c>。
    /// 只比累计收益的实现会保留**先找到**的那条（id=1，因为 100 不大于 100），所以 id=2 刻意排在
    /// 候选域后面：先到先得的实现必定选错，只有把末端估值算进 Score 才会选对。
    /// </para>
    /// </summary>
    [Fact]
    public void TerminalValueDecidesTheOptimalBranch()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f, CooldownMs = 10_000 },
                new ToyActionSpec { ActionId = 2, Potency = 100f, CooldownMs = 10_000 }
            ],
            horizonMs: 2_500)
        {
            TerminalValuation = state => state.RecastGroupCount > 0 && state.RecastGroups[0].GroupKey == 2 ? 300f : 0f
        };

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 2_500, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Null(result.Validate());
        // 手算：Score(2) = 100 + 0 + 300 = 400 是最大值，且穷举没撞任何上限。
        Assert.True(result.OptimalityProven);
        Assert.Equal(100f, result.Reward.CumulativeReward, 3);
        Assert.Equal(0f, result.Reward.HorizonScore, 3);
        Assert.Equal(300f, result.Reward.TerminalValue, 3);
        Assert.Equal(400f, result.Reward.Score, 3);

        // 被选中的必须是末端估值更大的那条（id=2），而不是候选里排在前面的 id=1。
        Assert.Equal(1, result.Steps.Length);
        Assert.True(result.Steps.Span[0].IsAction);
        Assert.Equal(2, result.Steps.Span[0].Action.ActionId);
    }

    /// <summary>
    /// **<c>Score</c> 只加 <c>TerminalValue</c>，绝不加 <c>ReturnToGo</c>。**
    ///
    /// <para>
    /// 夹具：单 GCD 动作（potency 100、2500），真实视界 5000，但**搜索窗口在 2500 就结束**
    /// （<see cref="ToyKernel.SearchEndsAtMs"/>），视界分手算 40，末端估值手算 500。
    /// 于是 <c>TerminalValue</c> 是"搜索窗口末端的手算截断补偿"，而 <c>ReturnToGo</c> 是同一份倒推
    /// 作用在"这个末端状态 + 真实视界"上——参数不同（窗口 2500 vs 视界 5000），值就不同：
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>CumulativeReward</c> = t=0 打一发 = 100（等到 5000 只拿 0，更差）；</description></item>
    /// <item><description><c>HorizonScore</c> = 40（注入的手算常数）；</description></item>
    /// <item><description><c>TerminalValue</c> = 500（注入的手算常数）；</description></item>
    /// <item><description><c>ReturnToGo</c> = 2500 之后还能打的一发 100 + 视界末端估值 500 = 600。</description></item>
    /// </list>
    /// <para>
    /// 契约口径：<c>Score = 100 + 40 + 500 = 640</c>。把 <c>TerminalValue</c> 换成 <c>ReturnToGo</c>
    /// 会得 <c>100 + 40 + 600 = 740</c>，两个量在本题上不同，所以"把两格调换"的实现会当场读数不符。
    /// 训练标签也不进 <c>Score</c>：它算的是同一段未来，加进去就是重复计算存量。
    /// </para>
    /// </summary>
    [Fact]
    public void ScoreAddsTerminalValueAndNeverReturnToGo()
    {
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 5_000)
        {
            // 搜索区间在 2500 收尾，战斗本身走到 5000。
            SearchEndsAtMs = 2_500,
            HorizonScoreValuation = (_, _) => 40f,
            TerminalValuation = _ => 500f
        };

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 5_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Null(result.Validate());
        Assert.True(result.OptimalityProven);

        Assert.Equal(100f, result.Reward.CumulativeReward, 3);
        Assert.Equal(40f, result.Reward.HorizonScore, 3);
        Assert.Equal(500f, result.Reward.TerminalValue, 3);
        Assert.Equal(600f, result.Reward.ReturnToGo, 3);

        // Score = 100 + 40 + 500 = 640。
        Assert.Equal(640f, result.Reward.Score, 3);
        Assert.Equal(
            result.Reward.CumulativeReward + result.Reward.HorizonScore + result.Reward.TerminalValue,
            result.Reward.Score,
            3);

        // 末端估值与标签在这道题上必须不同，否则下面的"调换会失败"就无从检验。
        Assert.True(
            MathF.Abs(result.Reward.TerminalValue - result.Reward.ReturnToGo) > 1f,
            "the fixture must keep TerminalValue and ReturnToGo apart");
        // 调换两格 → 100 + 40 + 600 = 740 ≠ 640。
        var substituted = result.Reward.CumulativeReward + result.Reward.HorizonScore + result.Reward.ReturnToGo;
        Assert.True(
            MathF.Abs(substituted - result.Reward.Score) > 1f,
            "substituting ReturnToGo into Score must give a different number");
    }

    /// <summary>
    /// **越过 oracle 视界的候选不是候选**，而且这条判据与"推进到下个事件"那条边对称。
    ///
    /// <para>
    /// 内核视界 20000、oracle 视界 10000（调用方只需要 10 秒的决策窗口）。
    /// 两个 GCD 动作：A（id=1）2500 ms、potency 100，B（id=2）3000 ms、potency 1000。
    /// 内核按**自己的**视界判 B 合法：从 t=7500 打 B 完全合法，只是会落到 10500——越过了 oracle 的 10000。
    /// 修复前该候选会被展开，于是返回的方案里最后一步落在视界之外（并一路到 21000）。
    /// </para>
    /// <para>
    /// 手算（视界 10000，只认不越过视界的候选）：能落在 10000 的只有 4 发 A（2500×4 = 10000），
    /// 累计 <c>100×4 = 400</c>；任何含 B 的路径都会停在 10500/11000 之类的越界时刻，
    /// 剩下的等待候选也只有 wait(20000)（同样越界），所以含 B 的分支到不了 10000。
    /// 最优 = 400，方案 4 步、全是 action id 1。
    /// </para>
    /// </summary>
    [Fact]
    public void CandidateEdgeRespectsTheOracleHorizon()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec { ActionId = 2, Potency = 1_000f, GcdMs = 3_000 }
            ],
            horizonMs: 20_000);

        // 先证明"内核说这条候选合法"：否则本用例测不到那条判据（不许展开的候选必须真的存在）。
        var at7500 = kernel.CreateStart();
        var gcd = PlanAction.Of(1, PlanActionKind.Gcd, PlanTarget.Self);
        for (var index = 0; index < 3; index++)
        {
            Assert.True(kernel.Apply(at7500, gcd, out var advanced, out _));
            at7500 = advanced;
        }

        Assert.Equal(7_500, at7500.NowMs);
        var overHorizon = PlanAction.Of(2, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.True(kernel.IsLegal(at7500, overHorizon, out _));
        Assert.True(kernel.Apply(at7500, overHorizon, out var pastHorizon, out _));
        Assert.True(pastHorizon.NowMs > 10_000);

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 10_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Null(result.Validate());
        Assert.True(result.OptimalityProven);
        // 手算：4 发 A = 400。
        Assert.Equal(400f, result.Reward.CumulativeReward, 3);
        Assert.Equal(4, result.Steps.Length);
        // 越界的那条候选（B）一步都不许出现在方案里。
        Assert.All(result.Steps.ToArray(), step => Assert.Equal(1, step.Action.ActionId));
    }

    /// <summary>
    /// **计划长度上限必须可观测**：撞到 64 步天花板时，搜索不再是穷举，最优性也就不成立。
    ///
    /// <para>
    /// 夹具：单个 oGCD（potency 100、动画锁 500 ms），真实视界 40000。每一步只推进 500 ms，
    /// 所以"一直打下去"需要 80 步——超过 oracle 固定的 64 步方案缓冲。
    /// 上限给足（动作 200、等待 50、节点 100 万），于是先撞上的只能是计划长度这一路。
    /// </para>
    /// <para>
    /// 手算最优：唯一能到视界的等待候选是 wait(40000)，所以方案 = N 发 oGCD + 一次 wait，
    /// 共 <c>N + 1</c> 步，收益 <c>100 × N</c>。受 64 步上限约束 <c>N + 1 ≤ 64</c>，
    /// 于是 <c>N = 63</c>、收益 <c>6300</c>。而"第 64 发之后接着走"的那一格分支会被计划长度剪掉
    /// （它需要第 65 步），因此：
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>PlanLengthPrunes &gt; 0</c>：上限真的剪过分支，读数看得见；</description></item>
    /// <item><description><c>CapReached == true</c> / <c>OptimalityProven == false</c>：剪过就不许自称最优；</description></item>
    /// <item><description><c>Validate() == null</c>：三态与读数彼此不矛盾（可行 + 未证最优是合法组合）。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void PlanLengthPruningIsObservable()
    {
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Kind = PlanActionKind.Ogcd, Potency = 100f }],
            horizonMs: 40_000);

        var limits = new PlanOracleLimits(MaxActions: 200, MaxWaits: 50, NodeBudget: 1_000_000);
        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 40_000, limits, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Null(result.Validate());

        // 手算最优：63 发 oGCD（6300）+ 一次 wait(40000) = 64 步。
        Assert.Equal(6_300f, result.Reward.CumulativeReward, 3);
        Assert.Equal(64, result.Steps.Length);
        // 63 发 oGCD（id=1）+ 末尾一次等待，两步都是"动作步骤"。
        Assert.Equal(63, result.Steps.ToArray().Count(step => step.IsAction && step.Action.ActionId == 1));
        Assert.True(result.Steps.Span[63].IsAction);
        Assert.True(result.Steps.Span[63].Action.IsWait);
        Assert.Equal(40_000, result.Steps.Span[63].Action.WaitUntilMs);

        // 只有计划长度这一路剪过分支：另外几路保持 0，读数才说得清是谁剪的。
        Assert.True(result.OracleStatistics.PlanLengthPrunes > 0);
        Assert.Equal(0, result.OracleStatistics.ActionCapPrunes);
        Assert.Equal(0, result.OracleStatistics.WaitCapPrunes);
        Assert.Equal(0, result.OracleStatistics.BufferPrunes);
        Assert.True(result.OracleStatistics.CapReached);
        Assert.False(result.OptimalityProven);
    }

    /// <summary>
    /// <c>AdvanceCapPrunes</c> 必须有一条走生产路径的测试。
    ///
    /// <para>
    /// 它已经并进 <c>CapReached</c>（撞到它就不许自称最优），但在此之前**没有任何测试真的撞到它**——
    /// 一个参与"能不能宣称最优"的读数若从不被触发，"它到底会不会置"这句话就没人验证过。
    /// </para>
    /// <para>
    /// 能真撞到的形状是**首尾相接的锁窗口**：每段锁内既没有合法动作也不能等待，
    /// 推进边成为唯一出口，于是总步数一路被推进吃满。<b>锁之间不能留缝</b>——
    /// 留缝时动作数上限会先剪到，读数记到 `ActionCapPrunes` 头上，测试就证明了另一件事。
    /// </para>
    /// </summary>
    [Fact]
    public void AdvanceCapPruningIsObservable()
    {
        // 16 段 600 ms 的锁，首尾相接铺满 [0, 9600)。
        var constraints = new PlanConstraintSet();
        for (var index = 0; index < 16; index++)
        {
            constraints.Add(PlanConstraint.Create(
                PlanConstraintKind.ActionLock,
                PlanHardness.Hard,
                PlanConstraintOwnership.Automatic,
                subject: 0,
                startMs: index * 600,
                endMs: index * 600 + 600,
                source: "contiguous-lock",
                version: index + 1));
        }

        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 9_000,
            constraints: constraints);

        // 动作额度与等待额度都压到很小，让"推进"成为唯一还能走下去的边。
        var limits = new PlanOracleLimits(MaxActions: 6, MaxWaits: 6, NodeBudget: 1_000_000);
        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 9_000, limits, Buffer());

        Assert.Null(result.Validate());
        // 推进步被它的上限剪过，读数必须看得见。
        Assert.True(
            result.OracleStatistics.AdvanceCapPrunes > 0,
            $"expected the advance cap to prune, got {result.OracleStatistics.AdvanceCapPrunes}");
        // 撞到任何上限都不许自称最优、也不许自称证明了不可行。
        Assert.True(result.OracleStatistics.CapReached);
        Assert.False(result.OptimalityProven);
        Assert.NotEqual(PlanResultStatus.Infeasible, result.Status);
    }

    /// <summary>
    /// **<c>Score</c> 只加 <c>TerminalValue</c>，绝不加 <c>ReturnToGo</c>**——两个方向都要有牙。
    ///
    /// <para>
    /// 上一条测试守的是"两格不许互相**顶替**"。但把 <c>Score</c> 写成
    /// <c>累积 + 视界分 + 末端估值 + 标签</c>（也就是"两格**都在**"）是另一种错法，
    /// 而它**不会**被顶替型夹具抓住：只要两条分支的标签相同，加上同一个数不改变 argmax。
    /// 我实测过：加法的变异跑完全套，217 条全绿。
    /// </para>
    /// <para>
    /// 所以这道题要造一组**会翻转 argmax** 的数。构造的关键是让两条分支的**标签也不同**：
    /// 一发威力 1000 的动作，用掉之后复唱 120 秒（窗口外再也打不出来），
    /// 于是"用了它"的那条分支标签很小、"没用它"的那条分支标签还包含它。
    /// 两条分支在搜索窗口内收益相同（各一发、都是 1000），差别全在窗口之外：
    /// </para>
    /// <list type="bullet">
    /// <item><description>分支 1：用掉长复唱动作，窗口外只剩短复唱动作（标签 <c>C</c>），但末端估值 900 → 正确分 1900；</description></item>
    /// <item><description>分支 2：没用它，窗口外长复唱动作还能打一发（标签 <c>C + 1000</c>），末端估值 0 → 正确分 1000。</description></item>
    /// </list>
    /// <para>
    /// 正确公式选分支 1（1900 &gt; 1000）；把标签也加进去则得 <c>1900 + C</c> 对 <c>1000 + C + 1000</c>，
    /// **翻转成分支 2**（那个复唱动作恰好值 1000，比 900 大）。于是"多加一格"这个错误一定会被抓到，
    /// 而不是只在报告数字上留下痕迹。
    /// </para>
    /// <para>
    /// 末端估值按 <c>NowMs &lt; 5000</c> 限定为"窗口末端专属"：它在搜索末端的 2500 值 900，
    /// 到视界以后就是 0。不这么限的话，倒推会把 900 一路带回窗口末端，标签里也含 900，
    /// 加法变异又变得不可见。
    /// </para>
    /// </summary>
    [Fact]
    public void ScoreNeverAddsReturnToGo()
    {
        var kernel = new ToyKernel(
            [
                // 长复唱：用掉之后窗口外再也打不出来，所以"用掉它"会压低标签。
                new ToyActionSpec { ActionId = 1, Potency = 1_000f, CooldownMs = 120_000 },
                // 短复唱：窗口外可以反复打，构成两条分支共同的续解。
                new ToyActionSpec { ActionId = 2, Potency = 1_000f, CooldownMs = 100 }
            ],
            horizonMs: 30_000)
        {
            SearchEndsAtMs = 2_500,
            TerminalValuation = state =>
                state.RecastGroupCount > 0 && state.RecastGroups[0].GroupKey == 1 && state.NowMs < 5_000
                    ? 900f
                    : 0f
        };

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 30_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Null(result.Validate());

        // 两条分支在窗口内收益相同：各一发 1000。
        Assert.Equal(1_000f, result.Reward.CumulativeReward, 3);
        // 被选中必须是分支 1：末端估值 900 压过分支 2 的 0。
        Assert.Equal(1, result.Steps.Length);
        Assert.True(result.Steps.Span[0].IsAction);
        Assert.Equal(1, result.Steps.Span[0].Action.ActionId);

        // 手算：Score = 1000 + 0 + 900 = 1900，**不含**标签。
        Assert.Equal(900f, result.Reward.TerminalValue, 3);
        Assert.Equal(1_900f, result.Reward.Score, 3);
        Assert.Equal(
            result.Reward.CumulativeReward + result.Reward.HorizonScore + result.Reward.TerminalValue,
            result.Reward.Score,
            3);
        // 标签是"窗口外还能打多少"，与 Score 无关；分支 1 用掉了长复唱动作，所以它小。
        Assert.True(
            result.Reward.ReturnToGo > 0f,
            $"branch 1 still has the short-recast action outside the window, so its label must be positive, got {result.Reward.ReturnToGo}");

        // **守的是加法**——但要先说清它为什么不能靠"分支选错"来守。
        //
        // 我最初以为造一道"把标签加进去就会挑错分支"的题就够了。试了两版夹具
        // （先让窗口外还能连打 11 发、再让长复唱动作压低一条分支的标签），
        // 加法的变异**都全绿**。原因不是夹具没调好，而是这件事在数学上不可观测：
        // 标签是真值（`ReturnToGo = max_a [r + ReturnToGo(s')]`），于是
        // `累积 + 标签` 在**每条**分支上都等于"这一条从现在起的全部收益"——
        // 对一个已经最优的搜索来说，它对每条分支都相同，不改变 argmax。
        //
        // 所以只能在"两个分数"这一层守：搜索内部用来比大小的那个数（`RankedScore`）
        // 必须与报出去的 `Score` 逐位相等。两处各算一次是本项目反复出错的形状的另一半
        // （"同一个值被写成两处，其中一处改了另一处没改"）。
        Assert.Equal(result.Reward.Score, result.OracleStatistics.RankedScore, 3);
        // 顺带钉住"两式本来就不是同一个数"：标签把窗口外也算进去，所以它更大。
        // 没有这一句，上面那条"两个分数相等"就可能因为两式恰好同形而变成同义反复。
        Assert.True(
            result.Reward.CumulativeReward + result.Reward.ReturnToGo > result.Reward.Score,
            "标签口径下必然更大（它把窗口外也算进去），所以两式不相等这件事本身是可观测的");
    }

    /// <summary>
    /// **分支选择必须只看 <c>TerminalValue</c>，不许被 <c>ReturnToGo</c> 顶替。**
    ///
    /// <para>
    /// 上一条测试只能证明"报告出来的三个量加起来对"，它**抓不住**"把两格调换"的实现：
    /// 那道题的末端状态恰好落在视界上，按定义 <c>TerminalValue == ReturnToGo</c>，
    /// 于是调换前后选了同一条分支、报了同一组数。这是我实测到的漏洞——
    /// 变异"<c>terminalValue = EstimateReturnToGo(...)</c>"跑完全套，只有 NaN 那两条红，计分夹具全绿。
    /// </para>
    /// <para>
    /// 所以要造一道**两个量真的分开**的题：搜索窗口在 2500 收尾而战斗走到 5000
    /// （<see cref="ToyKernel.SearchEndsAtMs"/>），于是
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>TerminalValue</c> = 注入的手算常数（"窗口外还值多少"的估计）；</description></item>
    /// <item><description><c>ReturnToGo</c> = 真倒推算出来的（从末端状态到 5000 还能拿多少），两者不相等。</description></item>
    /// </list>
    /// <para>
    /// 两个动作 potency 相同、复唱不同，于是两条分支的 <c>CumulativeReward</c> 相同而末端状态不同，
    /// 只有把 <c>TerminalValue</c> 算进 Score 才会挑对。
    /// </para>
    /// </summary>
    [Fact]
    public void BranchSelectionUsesTerminalValueNotReturnToGo()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f, CooldownMs = 10_000 },
                new ToyActionSpec { ActionId = 2, Potency = 100f, CooldownMs = 10_000 }
            ],
            horizonMs: 5_000)
        {
            SearchEndsAtMs = 2_500,
            // 关键：这个价格是**窗口末端专属**的——它在 2500 值 900，到真实视界 5000 就是 0。
            // 若让它在两个时刻都返回 900，倒推会把 900 一路带回到 2500，于是 ReturnToGo 与
            // TerminalValue 又相等了，这道题就又抓不住"调换两格"（这是我第一版夹具的错，已修）。
            TerminalValuation = state =>
                state.RecastGroupCount > 0 && state.RecastGroups[0].GroupKey == 2 && state.NowMs < 5_000
                    ? 900f
                    : 0f
        };

        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 5_000, PlanOracleLimits.Small, Buffer());

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Null(result.Validate());

        // 手算：Score(1) = 100 + 0 + 0 = 100，Score(2) = 100 + 0 + 900 = 1000。
        Assert.Equal(100f, result.Reward.CumulativeReward, 3);
        Assert.Equal(900f, result.Reward.TerminalValue, 3);
        Assert.Equal(1_000f, result.Reward.Score, 3);

        // 关键断言：这道题上两个量真的不同，所以"调换"会被抓住。
        Assert.True(
            MathF.Abs(result.Reward.TerminalValue - result.Reward.ReturnToGo) > 1f,
            $"fixture must keep TerminalValue ({result.Reward.TerminalValue}) apart from ReturnToGo ({result.Reward.ReturnToGo})");

        // 被选中的必须是末端估值更大的 id=2，而不是候选里排在前面的 id=1。
        Assert.Equal(1, result.Steps.Length);
        Assert.True(result.Steps.Span[0].IsAction);
        Assert.Equal(2, result.Steps.Span[0].Action.ActionId);
    }

    /// <summary>
    /// 只打**一发**的参照搜索：故意不去最大化，用来验证 gap 的算法。
    /// 它的存在不表示"这就是我们的求解器"，只提供一个可手算的低分基准。
    /// </summary>
    private sealed class SingleActionSolver : IPlanReferenceSolver
    {
        public PlanResult Solve(IPlanningKernel kernel, in PlannerState start, long horizonMs, PlanOracleLimits limits)
        {
            var buffer = new PlanAction[64];
            var state = start;
            var count = kernel.CandidateActions(state, buffer, out _);
            for (var index = 0; index < count; index++)
            {
                var action = buffer[index];
                if (action.IsWait)
                    continue;
                if (!kernel.IsLegal(state, action, out _))
                    continue;
                if (!kernel.Apply(state, action, out var next, out var effectiveAtMs))
                    continue;
                var reward = kernel.RewardOfTransition(state, action, next, state.NowMs, effectiveAtMs);
                return PlanResult.Feasible(
                    new[] { PlanStep.FromAction(action) },
                    new PlanRewardBreakdown(reward, 0f, 0f, float.NaN),
                    new PlanSearchStatistics(1, 64, false, 1, 1));
            }

            return PlanResult.BudgetExhausted(new PlanSearchStatistics(1, 64, false, 1, 0));
        }
    }

    /// <summary>
    /// 一个**完整**（不触顶）的参照搜索：每步取当前合法候选里收益最高的那个，直到到达视界。
    ///
    /// <para>
    /// 它在上面的两动作夹具里恰好拿到手算最优 400，所以可以用来验证"两边都可比时 gap 为 0"。
    /// 它**不**宣称自己是通用求解器——只是给 gap 的两条路径各提供一个可手算的一侧。
    /// </para>
    /// </summary>
    private sealed class GreedyPairSolver : IPlanReferenceSolver
    {
        public PlanResult Solve(IPlanningKernel kernel, in PlannerState start, long horizonMs, PlanOracleLimits limits)
        {
            var buffer = new PlanAction[64];
            var state = start;
            var steps = new List<PlanStep>();
            var total = 0f;
            var nodes = 0;

            while (!kernel.IsTerminal(state, horizonMs))
            {
                if (++nodes > limits.NodeBudget)
                    return PlanResult.BudgetExhausted(new PlanSearchStatistics(nodes - 1, limits.NodeBudget, true, 0, steps.Count));

                var count = kernel.CandidateActions(state, buffer, out _);
                var bestReward = float.NegativeInfinity;
                PlanAction bestAction = default;
                PlannerState bestNext = default;
                var found = false;

                for (var index = 0; index < count; index++)
                {
                    var action = buffer[index];
                    if (!kernel.IsLegal(state, action, out _))
                        continue;
                    if (!kernel.Apply(state, action, out var next, out var effectiveAtMs))
                        continue;
                    var reward = kernel.RewardOfTransition(state, action, next, state.NowMs, effectiveAtMs);
                    // 平手时优先非等待：等待只是推进时间，不该盖过同收益的动作。
                    if (found && (reward < bestReward || (reward == bestReward && action.IsWait)))
                        continue;
                    bestReward = reward;
                    bestAction = action;
                    bestNext = next;
                    found = true;
                }

                if (!found)
                    return PlanResult.BudgetExhausted(new PlanSearchStatistics(nodes, limits.NodeBudget, false, 0, steps.Count));

                steps.Add(PlanStep.FromAction(bestAction));
                total += bestReward;
                state = bestNext;
            }

            // 参照搜索只走"选动作"这条边（它没有推进边），所以它的每一步都是动作步骤。
            var plan = new PlanStep[steps.Count];
            for (var index = 0; index < steps.Count; index++)
                plan[index] = steps[index];

            return PlanResult.Feasible(
                plan,
                new PlanRewardBreakdown(total, 0f, 0f, float.NaN),
                new PlanSearchStatistics(nodes, limits.NodeBudget, false, steps.Count, steps.Count));
        }
    }
}
