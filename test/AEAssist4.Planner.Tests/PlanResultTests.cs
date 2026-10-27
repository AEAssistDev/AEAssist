using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 结果三态（<c>docs/contracts/planner-v1.md</c> "结果三态"）：三态不得混同，
/// 尤其"预算耗尽但没找到"不得标成"不可行"。
///
/// <para>
/// 这条契约最容易被违反的方式不是写错代码，而是**图省事**：搜索没找到解就直接报不可行。
/// 那样调用方会认为"没有任何方案"，而事实是"我们没找到"。两者对上层决策完全不同
/// （前者意味着应当放弃，后者意味着应当换更贵的搜索）。
/// </para>
/// <para>
/// 本测试**不**检查硬约束合规（契约把硬合法性交给外部 mask / 可行性检查），
/// 只检查"三态与方案/证据的形状一致"。
/// </para>
/// </summary>
public sealed class PlanResultTests
{
    // 一个可读的收益拆解（三个收益量齐全、标签未知）。
    private static PlanRewardBreakdown Reward(float cumulative = 10f, float horizon = 2f) =>
        new(cumulative, horizon, TerminalValue: 0f, ReturnToGo: float.NaN);

    /// <summary>三态取值互不相同，且只有三档（不许偷偷加第四档来规避分类）。</summary>
    [Fact]
    public void ExactlyThreeStatusesExist()
    {
        var values = Enum.GetValues<PlanResultStatus>();
        Assert.Equal(3, values.Length);
        Assert.Contains(PlanResultStatus.Feasible, values);
        Assert.Contains(PlanResultStatus.BudgetExhaustedWithoutFeasible, values);
        Assert.Contains(PlanResultStatus.Infeasible, values);
    }

    /// <summary>可行结果带方案，且自检通过；证据必须为空（可行就没有"不可行证据"）。</summary>
    [Fact]
    public void FeasibleCarriesStepsAndNoEvidence()
    {
        var result = PlanResult.Feasible(
            new[] { PlanStep.FromAction(PlanAction.Wait(1_000)) },
            Reward(),
            new PlanSearchStatistics(5, 10, false, 3, 2));

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.Null(result.Validate());
        Assert.Single(result.Steps.ToArray());
        Assert.True(result.Evidence.IsEmpty);
    }

    /// <summary>
    /// **可行允许空方案**："什么都不做直到视界"本身就是一个合法方案（没有义务要求时必须能被选出来）。
    /// 这与"非可行必须空方案"不矛盾：前者说可以有，后者说必须为空。
    /// </summary>
    [Fact]
    public void FeasibleAllowsEmptyPlan()
    {
        var result = PlanResult.Feasible(
            ReadOnlyMemory<PlanStep>.Empty,
            Reward(),
            PlanSearchStatistics.None);

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.True(result.Steps.IsEmpty);
        Assert.Null(result.Validate());
    }

    /// <summary>可行但总分读不出来（某个收益量是 NaN）要被自检挡下：上层没法比较两个方案。</summary>
    [Fact]
    public void FeasibleWithoutReadableScoreFailsValidation()
    {
        var result = PlanResult.Feasible(
            new[] { PlanStep.FromAction(PlanAction.Wait(500)) },
            new PlanRewardBreakdown(1f, 0f, float.NaN, float.NaN),
            PlanSearchStatistics.None);

        Assert.NotNull(result.Validate());
    }

    /// <summary>预算耗尽：不许带方案，也不许带不可行证据（它不是证明）。</summary>
    [Fact]
    public void BudgetExhaustedCarriesNeitherStepsNorEvidence()
    {
        var result = PlanResult.BudgetExhausted(new PlanSearchStatistics(100, 100, true, 6, 4));

        Assert.Equal(PlanResultStatus.BudgetExhaustedWithoutFeasible, result.Status);
        Assert.Null(result.Validate());
        Assert.True(result.Steps.IsEmpty);
        Assert.True(result.Evidence.IsEmpty);
        Assert.False(result.OptimalityProven);
    }

    /// <summary>不可行必须带证据；没有证据的不可行等于拒绝解释。</summary>
    [Fact]
    public void InfeasibleRequiresEvidence()
    {
        Assert.Throws<ArgumentException>(() => PlanResult.Infeasible(
            ReadOnlyMemory<PlanInfeasibilityEvidence>.Empty,
            new PlanSearchStatistics(10, 10, false, 6, 3)));

        var evidence = PlanInfeasibilityEvidence.Single(
            PlanInfeasibilityKind.WindowTooShort,
            5_000,
            PlanEvidenceParty.FromSubject(42, "targetable-window"),
            "window is shorter than one gcd");

        var result = PlanResult.Infeasible(new[] { evidence }, new PlanSearchStatistics(10, 10, false, 6, 3));
        Assert.Equal(PlanResultStatus.Infeasible, result.Status);
        Assert.Null(result.Validate());
        Assert.Single(result.Evidence.ToArray());
    }

    /// <summary>
    /// **不可行必须有可证的凭据**：触顶或剪枝过的搜索不许报不可行。
    ///
    /// <para>
    /// 这条有牙：它不靠"两种枚举名不同"这种同义反复，而是真的把"触顶"塞进一个不可行结果里，
    /// 要求自检把它判成不一致。同样的检查也挡"预算耗尽被写成不可行"。
    /// </para>
    /// </summary>
    [Fact]
    public void InfeasibleIsRejectedWhenASearchLimitWasReached()
    {
        var evidence = PlanInfeasibilityEvidence.Single(
            PlanInfeasibilityKind.ObligationUnreachable,
            5_000,
            PlanEvidenceParty.FromSubject(7, "obligation"),
            "no legal sequence reaches the deadline");

        // (a) 节点预算触顶却报不可行：不成立，那是"没搜完"。
        var budgetReached = PlanResult.Infeasible(
            new[] { evidence },
            new PlanSearchStatistics(100, 100, true, 6, 6));
        Assert.NotNull(budgetReached.Validate());

        // (b) 动作数/等待数/缓冲剪枝过（BudgetReached 为假但 CapReached 为真）也一样不成立。
        var capReached = PlanResult.Infeasible(
            new[] { evidence },
            new PlanSearchStatistics(40, 100, false, 6, 6),
            new PlanOracleStatistics(
                new PlanSearchStatistics(40, 100, false, 6, 6),
                CapReachedByLimits: true,
                ActionCapPrunes: 0,
                WaitCapPrunes: 3,
                BufferPrunes: 0,
                PlanLengthPrunes: 0));
        Assert.NotNull(capReached.Validate());

        // (b2) 只被推进上限剪过（其余几路都是 0）也必须算"剪枝过"：
        // 推进步骤不是动作，但它同样能砍掉分支，漏记它就等于让被砍过的搜索自称穷举完成。
        var advanceReached = PlanResult.Infeasible(
            new[] { evidence },
            new PlanSearchStatistics(40, 100, false, 6, 6),
            new PlanOracleStatistics(
                new PlanSearchStatistics(40, 100, false, 6, 6),
                CapReachedByLimits: false,
                ActionCapPrunes: 0,
                WaitCapPrunes: 0,
                BufferPrunes: 0,
                PlanLengthPrunes: 0)
            {
                AdvanceCapPrunes = 2
            });
        Assert.True(advanceReached.OracleStatistics.CapReached);
        Assert.NotNull(advanceReached.Validate());

        // (c) 真的穷举走完、没有剪枝：这才成立。
        var honest = PlanResult.Infeasible(
            new[] { evidence },
            new PlanSearchStatistics(40, 100, false, 6, 6),
            new PlanOracleStatistics(
                new PlanSearchStatistics(40, 100, false, 6, 6),
                CapReachedByLimits: false,
                ActionCapPrunes: 0,
                WaitCapPrunes: 0,
                BufferPrunes: 0,
                PlanLengthPrunes: 0));
        Assert.Null(honest.Validate());
    }

    /// <summary>
    /// **预算耗尽永远不是不可行**：把触顶读数的结果强行当不可行，任何工厂都做不出来。
    ///
    /// <para>
    /// 牙在这里：三个工厂各产一个结果，要求"状态为 Infeasible"与"触顶读数"不同时出现；
    /// 并且不可行结果的证据非空、预算耗尽结果的证据必空。这条断言在修复前是自明的
    /// （只比较两个枚举常量），现在它真的约束了工厂的输出。
    /// </para>
    /// </summary>
    [Fact]
    public void NoFactoryProducesInfeasibleFromTruncatedSearch()
    {
        var truncated = new PlanSearchStatistics(100, 100, true, 6, 4);
        var evidence = PlanInfeasibilityEvidence.Single(
            PlanInfeasibilityKind.ResourceUnreachable,
            1_000,
            PlanEvidenceParty.FromSubject(1, "truncated"),
            "bucket");

        var results = new[]
        {
            PlanResult.Feasible(new[] { PlanStep.FromAction(PlanAction.Wait(100)) }, Reward(), truncated),
            PlanResult.BudgetExhausted(truncated),
            PlanResult.Feasible(ReadOnlyMemory<PlanStep>.Empty, Reward(), truncated)
        };

        foreach (var result in results)
        {
            Assert.NotEqual(PlanResultStatus.Infeasible, result.Status);
            Assert.False(result.OptimalityProven);
        }

        // 反向：不可行必须带证据；预算耗尽必须不带证据。
        Assert.True(PlanResult.BudgetExhausted(truncated).Evidence.IsEmpty);
        Assert.False(PlanResult.Infeasible(new[] { evidence }, new PlanSearchStatistics(10, 10, false, 6, 3)).Evidence.IsEmpty);
    }

    /// <summary>紧急策略标记必须显式透出：用了就要让上层看得见（只留一个布尔追不到出处）。</summary>
    [Fact]
    public void EmergencyPolicyIsVisibleOnResult()
    {
        var result = PlanResult.Feasible(
            new[] { PlanStep.FromAction(PlanAction.Wait(500)) },
            Reward(1f, 0f),
            PlanSearchStatistics.None,
            emergencyPolicySource: "boss-dying-burst");

        Assert.True(result.UsedEmergencyPolicy);
        Assert.Equal("boss-dying-burst", result.EmergencyPolicySource);
    }

    /// <summary>预算读数自洽：报"耗尽"必须真的触到节点上限。</summary>
    [Fact]
    public void ExhaustionRequiresActuallyReachingTheBudget()
    {
        var lying = new PlanSearchStatistics(ExpandedNodes: 3, NodeBudget: 100, BudgetReached: true, DepthLimit: 6, MaxDepthReached: 2);
        Assert.False(lying.IsExhausted);
        Assert.NotNull(lying.ValidateExhaustion());

        var honest = new PlanSearchStatistics(ExpandedNodes: 100, NodeBudget: 100, BudgetReached: true, DepthLimit: 6, MaxDepthReached: 6);
        Assert.True(honest.IsExhausted);
        Assert.Null(honest.ValidateExhaustion());
    }

    /// <summary>
    /// **匿名的证据不算证据**：三类证据各有各的身份来源，一个都不占的那条必须被拦下。
    ///
    /// <para>
    /// 契约（"结果三态"）要求单方证据携带"一条约束的身份**加**截止时刻"，并要求
    /// "拿不出任何可复核的身份，就只能报 `BudgetExhaustedWithoutFeasible`"。
    /// 修复前这条**形同虚设**：`Single(kind, atMs, PlanEvidenceParty.None, ...)` 能一路通过自检，
    /// 于是 `Infeasible` 可以挂着一个什么都没说的证据出门——上层既不能去改它也不能去问它。
    /// </para>
    /// <para>
    /// 牙在这里：同一个结果，只把身份填上就通过，拿掉就红。断言的是那一栏本身，
    /// 不是"三态枚举互不相同"那种同义反复。
    /// </para>
    /// </summary>
    [Fact]
    public void InfeasibleRejectsEvidenceThatNamesNothing()
    {
        var statistics = new PlanSearchStatistics(10, 10, false, 6, 3);

        // 什么都没点名：不许当证据。
        var anonymous = PlanInfeasibilityEvidence.Single(
            PlanInfeasibilityKind.ObligationUnreachable,
            1_000,
            PlanEvidenceParty.None,
            "no identity at all");
        Assert.False(anonymous.NamesIdentity);

        var rejected = PlanResult.Infeasible(new[] { anonymous }, statistics);
        Assert.Equal(
            "infeasible carries evidence that names no constraint, party or domain",
            rejected.Validate());

        // 补上那条约束的 id：同一形状立刻成立。
        var named = PlanInfeasibilityEvidence.Single(
            PlanInfeasibilityKind.ObligationUnreachable,
            1_000,
            PlanEvidenceParty.None,
            "obligation at the deadline") with { ConstraintId = 7, DeadlineMs = 1_000 };
        Assert.True(named.NamesIdentity);
        Assert.Null(PlanResult.Infeasible(new[] { named }, statistics).Validate());

        // 只给主体、不给 id 也算点名（那是"哪一方"而不是"哪一条"）。
        var byParty = PlanInfeasibilityEvidence.Single(
            PlanInfeasibilityKind.WindowTooShort,
            2_000,
            PlanEvidenceParty.FromSubject(42, "targetable-window"),
            "window too short");
        Assert.True(byParty.NamesIdentity);
        Assert.Null(PlanResult.Infeasible(new[] { byParty }, statistics).Validate());

        // 穷举类不带主体是**正确**的（它靠域规模说话），不许被这条新检查误伤。
        var exhaustive = PlanInfeasibilityEvidence.DomainExhaustive(0, candidateTotal: 3, expandedNodes: 2, detail: "exhausted");
        Assert.True(exhaustive.NamesIdentity);
        Assert.Null(PlanResult.Infeasible(new[] { exhaustive }, statistics).Validate());
    }

    /// <summary>
    /// **"没报排序分数"必须读成"不知道"，不能读成 0。**
    ///
    /// <para>
    /// <see cref="PlanOracleStatistics"/> 是 <c>readonly record struct</c>，而结构体的
    /// <c>default</c> / <c>new()</c> **不执行**属性初始化器。于是"<c>RankedScore</c> 默认 <c>NaN</c>"
    /// 这种写法在 <c>default</c> 上会静默给出 0——而四个结果工厂的
    /// <c>oracleStatistics</c> 形参默认值都是 <c>default</c>，
    /// 所以任何非 oracle 结果都会报"按 0 分排的"。
    /// </para>
    /// <para>
    /// 这与本项目一贯的一条规矩正面冲突：未知不许写成 0。修法是让"报没报过"由
    /// <see cref="PlanOracleStatistics.HasRankedScore"/> 判定，取值时按它分流。
    /// 牙在这里：三个"没报"的形状都必须是 <c>NaN</c>，而真的报了 0 分时必须是 0 而不是 <c>NaN</c>
    /// ——后一半防止把"分数确实是 0"也误判成"没报"。
    /// </para>
    /// </summary>
    [Fact]
    public void UnreportedRankedScoreReadsAsUnknownNotZero()
    {
        // (a) 结构体默认值：这是四个工厂的形参默认值，也是问题真实发生的那一格。
        var byDefault = default(PlanOracleStatistics);
        Assert.False(byDefault.HasRankedScore);
        Assert.True(float.IsNaN(byDefault.RankedScore));

        // (b) new()：与 default 同义。
        var constructed = new PlanOracleStatistics();
        Assert.False(constructed.HasRankedScore);
        Assert.True(float.IsNaN(constructed.RankedScore));

        // (c) 非 oracle 结果（oracle 读数取默认值）同样读作未知。
        var plain = PlanResult.BudgetExhausted(new PlanSearchStatistics(10, 100, false, 6, 3));
        Assert.True(float.IsNaN(plain.OracleStatistics.RankedScore));

        // (d) **反方向**：真的报了 0 分，读出来必须是 0，不能因为 0 与"未初始化"同形而丢掉。
        var reportedZero = new PlanOracleStatistics { RankedScore = 0f };
        Assert.True(reportedZero.HasRankedScore);
        Assert.Equal(0f, reportedZero.RankedScore);

        // (e) 真报了非零值：原样读出。
        var reported = new PlanOracleStatistics { RankedScore = 640f };
        Assert.True(reported.HasRankedScore);
        Assert.Equal(640f, reported.RankedScore);

        // (f) **"没报"只有一种编码。** 显式赋 NaN 与 default 必须逐位相同，
        // 否则两份可观测完全一样的读数（都读 NaN + false）会 Equals=false、哈希不同——
        // 那是同一件事的两种表示，任何人拿它做字典键或去重都会踩到。
        var explicitNaN = new PlanOracleStatistics { RankedScore = float.NaN };
        Assert.Equal(byDefault, explicitNaN);
        Assert.Equal(byDefault.GetHashCode(), explicitNaN.GetHashCode());

        // (g) **"报了 0 分"与"没报"必须不等。** 这是上一格的反方向：
        // 若为了让 (f) 成立而把"报过"也压进数值，这格就会红。
        Assert.NotEqual(byDefault, reportedZero);
        Assert.True(float.IsNaN(byDefault.RankedScore));
        Assert.Equal(0f, reportedZero.RankedScore);
    }

    /// <summary>
    /// **"我搞不清"那一档同样不许说空话。**
    ///
    /// <para>
    /// 契约（`planner-v1.md`「结果三态」）对"被未知解禁卡住"这一类的要求与不可行档**是同一句**：
    /// 证据必须点名那条约束，不能只说"域空了"。此前这个自检只查了 `Kind`
    /// （"是不是未知类"），没查"有没有点名"，于是一条两个空主体、`ConstraintId = 0` 的
    /// 未知类证据能一路通过——上层拿到一条既不能去问也不能去改的理由。
    /// </para>
    /// <para>
    /// 这一档的注释曾经写着"必须真的点名那条约束"，而代码里没有对应检查——
    /// 与本项目已经出过两次的毛病同形（注释承诺了一个不存在的检查）。
    /// 牙在这里：同一条证据补上 `ConstraintId` 就通过，拿掉就红。
    /// </para>
    /// <para>
    /// 顺带钉住另一件事：这一档**仍然**拒绝冲突类证据（那是通往"不可行"的后门），
    /// 两条拒绝理由必须是两句不同的话，否则修 A 会把 B 的断言一起改绿。
    /// </para>
    /// </summary>
    [Fact]
    public void UnknownForbidsDecisionRejectsEvidenceThatNamesNothing()
    {
        var statistics = new PlanSearchStatistics(10, 10, false, 6, 3);

        // 什么都没点名。
        var anonymous = new PlanInfeasibilityEvidence(
            PlanInfeasibilityKind.UnknownReleaseBlocksDomain,
            Party1: PlanEvidenceParty.None,
            Party2: PlanEvidenceParty.None,
            AtMs: 1_000,
            Detail: "the domain is empty, somehow");
        Assert.False(anonymous.NamesIdentity);

        var rejected = PlanResult.UnknownForbidsDecision(new[] { anonymous }, statistics);
        Assert.Equal("budget-exhausted carries evidence that names no constraint", rejected.Validate());

        // 点名那条约束就成立——这是生产路径的真实形状（oracle 会填 Party1）。
        var named = PlanInfeasibilityEvidence.Single(
            PlanInfeasibilityKind.UnknownReleaseBlocksDomain,
            2_500,
            PlanEvidenceParty.FromSubject(0, "future-unknown-release-lock"),
            "the domain is empty until an unknown instant");
        Assert.True(named.NamesIdentity);
        Assert.Null(PlanResult.UnknownForbidsDecision(new[] { named }, statistics).Validate());

        // 只给 id、不给主体也算点名：这是那条约束的身份，能被上层拿去追问。
        var byId = anonymous with { ConstraintId = 11 };
        Assert.True(byId.NamesIdentity);
        Assert.Null(PlanResult.UnknownForbidsDecision(new[] { byId }, statistics).Validate());

        // 冲突类证据仍然不许出现在这一档：那会把"不知道"变成"证明"。
        var conflicting = PlanInfeasibilityEvidence.Single(
            PlanInfeasibilityKind.WindowTooShort,
            1_000,
            PlanEvidenceParty.FromSubject(1, "targetable-window"),
            "window too short");
        Assert.Equal(
            "budget-exhausted carries non-unknown evidence (that would smuggle in a proof)",
            PlanResult.UnknownForbidsDecision(new[] { conflicting }, statistics).Validate());
    }
}
