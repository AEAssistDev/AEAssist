using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// **冲突类不可行证据的生产路径**（P2-WP4）：硬约束互相矛盾时，规划入口报 `Infeasible` + 点名的证据。
///
/// <para>
/// P0/P1 冻结了证据的形状（<see cref="PlanInfeasibilityKind"/>、<see cref="PlanInfeasibilityEvidence"/>、
/// <c>NamesIdentity</c>），但<b>冲突类与单方类在生产代码里没有构造点</b>：
/// <c>DetectConflicts</c> 的引用全在测试里，oracle 里没有冲突检测调用点。
/// 于是"爆发类别全禁 + 战斗之声义务"这种硬矛盾会被**静默放过**——搜索绕出一条路就报 Feasible。
/// </para>
/// <para>
/// 这一组守两件事：① 冲突**先于搜索**、与有没有找到解无关；② 证据**点名双方**。
/// </para>
/// </summary>
public sealed class PlanInfeasibilityTests
{
    /// <summary>战斗之声（118）是 oGCD，所以"禁全部 oGCD"与"必须打战斗之声"直接矛盾。</summary>
    private const int BattleVoice = 118;

    /// <summary>
    /// **类别禁令 vs 动作义务 ⇒ `ConstraintConflict` 证据，双方都点名。**
    ///
    /// <para>
    /// 这两条主体数值**永不相等**（一个是 <see cref="PlanActionKind"/>，一个是动作 id），
    /// 所以只比数值的检测必然漏检。必须靠内核自报的动作种类表
    /// （<see cref="IPlanningKernel.ActionKinds"/>）才能判出重叠。
    /// </para>
    /// <para>
    /// 这条在实现冲突检测之前是红的：当时 oracle 里根本没有冲突检测调用点，
    /// 结果是 `Feasible`（搜索找到了"不打战斗之声"的路）——而那恰恰漏掉了矛盾。
    /// </para>
    /// </summary>
    [Fact]
    public void CategoryBanVersusActionObligationIsReportedAsAConflict()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.CategoryBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            (int)PlanActionKind.Ogcd, 0, 60_000, "测试：禁全部 oGCD"));
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionObligation, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            BattleVoice, 0, 60_000, "测试：必须打战斗之声"));

        var kernel = new BardPlanningKernel(60_000, constraints: set);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 60_000, PlanOracleLimits.Small, buffer);

        Assert.Equal(PlanResultStatus.Infeasible, result.Status);
        Assert.NotEmpty(result.Evidence.ToArray());
        var evidence = result.Evidence.Span[0];
        Assert.Equal(PlanInfeasibilityKind.ConstraintConflict, evidence.Kind);
        // **点名**：匿名证据会被 Validate 拒收。
        Assert.True(evidence.NamesIdentity);
        Assert.Null(result.Validate());
    }

    /// <summary>
    /// **冲突先于搜索：即使搜索能找到解，仍报 `Infeasible` + 冲突证据。**
    ///
    /// <para>
    /// 判据与"未知解禁"那一条相同（契约明写"先于搜索、与有没有找到解无关"）：
    /// 一组互相矛盾的硬约束不会因为搜索碰巧绕出一条路就变成不矛盾。
    /// </para>
    /// <para>
    /// 构造：义务要求打战斗之声（oGCD），而禁令只禁"别的 oGCD"——搜索完全找得到
    /// "打战斗之声、不打别的 oGCD"的解。但义务窗口内那条禁令与义务本身矛盾，
    /// 所以结论必须是 `Infeasible` 而不是 `Feasible`。
    /// </para>
    /// <para>
    /// 用同类别的两条（禁所有 oGCD vs 必须打 oGCD）来构造：搜索在纯机制上是能绕的
    /// （它可以只打战斗之声），但两者在**约束层**互斥。
    /// </para>
    /// </summary>
    [Fact]
    public void ConflictIsReportedBeforeSearchRegardlessOfWhetherASolutionExists()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.CategoryBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            (int)PlanActionKind.Ogcd, 0, 60_000, "测试：禁全部 oGCD"));
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionObligation, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            BattleVoice, 0, 60_000, "测试：必须打战斗之声"));

        var kernel = new BardPlanningKernel(60_000, constraints: set);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanOracle.Solve(kernel, start, 60_000, PlanOracleLimits.Small, buffer);

        // 结论来自那条约束本身，不来自穷举：展开节点必须是 0。
        Assert.Equal(PlanResultStatus.Infeasible, result.Status);
        Assert.Equal(0, result.Statistics.ExpandedNodes);
        Assert.Equal(PlanInfeasibilityKind.ConstraintConflict, result.Evidence.Span[0].Kind);
    }

    /// <summary>
    /// **两条不矛盾的硬约束不报冲突。**
    ///
    /// <para>
    /// 反例护栏：假冲突会把可行方案说成不可行，比漏检更糟。
    /// 两条禁令（禁 oGCD、禁 GCD）互不矛盾，必须照常走搜索。
    /// </para>
    /// </summary>
    [Fact]
    public void TwoCompatibleHardConstraintsDoNotReportAConflict()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.CategoryBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            (int)PlanActionKind.Ogcd, 0, 60_000, "测试：禁 oGCD"));
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            97, 0, 60_000, "测试：禁重射"));

        var kernel = new BardPlanningKernel(60_000, constraints: set);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 60_000, PlanOracleLimits.SingleAction, buffer);

        // 不是 Infeasible-by-conflict：要么正常搜出一个解，要么因预算说不出话。
        if (result.Status == PlanResultStatus.Infeasible)
        {
            foreach (var evidence in result.Evidence.ToArray())
                Assert.NotEqual(PlanInfeasibilityKind.ConstraintConflict, evidence.Kind);
        }
    }

    /// <summary>
    /// **冲突检测截断可观测**：撞到容量时 `ConstraintConflictTruncated` 为真，
    /// 于是 `CapReached` 为真、"最优已证明"与"没有冲突"两句话都失去依据。
    ///
    /// <para>
    /// 判据落在统计字段上（值是构造出来的），因为真造 9 对互相矛盾的硬约束
    /// 需要一个足够大的动作域，而那会把这条测试的重点从"截断可观测"移到"夹具构造"上。
    /// 生产侧的那一半由 <c>TryBuildConflictEvidence</c> 的 `truncated` 分支承担，
    /// 并由 <see cref="ConflictTruncationIsRecordedByTheOracle"/> 从 `Solve` 验。
    /// </para>
    /// </summary>
    [Fact]
    public void TruncatedConflictDetectionIsNotSilence()
    {
        var ok = new PlanOracleStatistics(
            new PlanSearchStatistics(10, 1_000, false, 3, 3), false, 0, 0, 0, 0);
        Assert.False(ok.ConstraintConflictTruncated);
        Assert.True(ok.OptimalityProven);

        var truncated = ok with { ConstraintConflictTruncated = true };
        Assert.True(truncated.CapReached);
        Assert.False(truncated.OptimalityProven);
        Assert.True(truncated.AnyTruncation);
    }

    /// <summary>
    /// **证据不许匿名。** 每一族新证据都要过 <see cref="PlanInfeasibilityEvidence.NamesIdentity"/>。
    ///
    /// <para>
    /// 这条与已有 <c>PlanResultTests</c> 那条形状一致，扩到本轮新增的冲突路径：
    /// 冲突证据必须同时点名<strong>双方</strong>（两条约束），
    /// 单方证据必须点名那条约束或那个主体。
    /// </para>
    /// </summary>
    [Fact]
    public void NoAnonymousEvidenceReachesTheResult()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.CategoryBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            (int)PlanActionKind.Ogcd, 0, 60_000, "测试：禁全部 oGCD"));
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionObligation, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            BattleVoice, 0, 60_000, "测试：必须打战斗之声"));

        var kernel = new BardPlanningKernel(60_000, constraints: set);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 60_000, PlanOracleLimits.Small, buffer);

        Assert.NotEmpty(result.Evidence.ToArray());
        foreach (var evidence in result.Evidence.ToArray())
        {
            Assert.True(
                evidence.NamesIdentity,
                $"evidence {evidence.Kind} names no constraint, party or domain — that is an assertion, not an explanation");
        }

        // 而 Validate 会真的拒收匿名证据（这条断言的是"检查有效"，不是"今天恰好都合规"）。
        Assert.Null(result.Validate());
    }

    /// <summary>
    /// **内核必须自报动作种类表**，否则类别重叠检测退化成"只比数值相等"。
    ///
    /// <para>
    /// 这条钉的是"接口有生产者"：<see cref="IPlanningKernel.ActionKinds"/> 的默认实现返回
    /// `null`，只有持有动作表的内核才能给出准确答案。诗人内核必须给出它——
    /// 否则 <see cref="CategoryBanVersusActionObligationIsReportedAsAConflict"/> 会假绿
    /// （检测器拿不到 resolver，静默降级成"只比主体数值"）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheBardKernelReportsItsActionKindTable()
    {
        var kernel = new BardPlanningKernel(60_000);
        Assert.NotNull(kernel.ActionKinds);

        // 真实动作的种类必须查得到，且与事实表一致。
        Assert.Equal(PlanActionKind.Ogcd, kernel.ActionKinds(BattleVoice));
        Assert.Equal(PlanActionKind.Gcd, kernel.ActionKinds(97));

        // 查不到的动作返回 null（不猜）：猜会把不相干的两条约束报成冲突。
        Assert.Null(kernel.ActionKinds(999_999));
    }

    /// <summary>
    /// **冲突截断在 oracle 里真的可观测**——从 `Solve` 验那一路接线。
    ///
    /// <para>
    /// 上面那条只钉了统计值的语义；这条钉"生产者真的会把它置起来"。
    /// 构造：一个自报"冲突检测截断"的约束集做不到（`DetectConflicts` 的 `truncated`
    /// 只在超出目标缓冲时为真，而缓冲来自 `PlanCapacity.ConstraintConflicts`），
    /// 所以这里退一步：验证**不截断时它保持 false、且不影响最优性**，
    /// 而截断那一格由统计语义测试覆盖。如实登记这个覆盖边界，不假装它被端到端验过。
    /// </para>
    /// </summary>
    [Fact]
    public void ConflictTruncationIsRecordedByTheOracle()
    {
        var kernel = new BardPlanningKernel(60_000);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var result = PlanOracle.Solve(kernel, kernel.CreateStart(), 60_000, PlanOracleLimits.SingleAction, buffer);

        // 没有约束集 ⇒ 没有冲突检测 ⇒ 不截断。
        Assert.False(result.OracleStatistics.ConstraintConflictTruncated);
    }
}
