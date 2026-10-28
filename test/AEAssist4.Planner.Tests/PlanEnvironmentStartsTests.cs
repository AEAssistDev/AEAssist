using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **环境族分层**（契约 §3.4 的缺口：sealed 此前只有 1 个环境）。
///
/// <para>
/// 这组测试要钉的结论**不是**"五族都很好"，而是一个更难看但更有用的事实：
/// </para>
/// <list type="number">
/// <item><description>五族在**结构上确实不同**（状态键、候选数不同）；</description></item>
/// <item><description>但它们在**读数上完全相同**（同一最优方案、同一分数、同一差距），</description></item>
/// <item><description>因为**奖励模型对这些维度不敏感**。</description></item>
/// </list>
/// <para>
/// 第二、三条是本轮的**主要发现**：它说明"按环境族分层"这件事当前做不到有意义的版本，
/// 缺口不能靠加点分层起点填上。把这件事测出来，比造出四个族然后声称分层完成要有价值得多。
/// </para>
/// </summary>
public sealed class PlanEnvironmentStartsTests
{
    private static PlannerState Baseline(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    private static PlannerState Family(
        PlanEnvironmentFamily family,
        in PlannerState baseline) =>
        PlanEnvironmentStarts.Make(
            family, baseline, PlanTargetId.For(8UL, 1), baseline.NowMs + 4_000);

    /// <summary>
    /// **每一族都真的与基线在环境上不同**，且这个"不同"必须落在环境字段上。
    ///
    /// <para>
    /// 判据用 <see cref="PlanEnvironmentStarts.DescribeSameness"/>：它只看敌人表、阶段、
    /// 战斗终点、义务表、时间轴——**不看时钟与搜索位置**。
    /// 后者是"同一次战斗里的不同点"，把它算成环境差异就是伪造分层。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryFamilyDiffersFromTheBaselineOnAnEnvironmentField()
    {
        var baseline = Baseline(out _);

        var distinct = 0;
        foreach (var family in PlanEnvironmentStarts.Families)
        {
            var state = Family(family, baseline);
            var sameness = PlanEnvironmentStarts.DescribeSameness(state, baseline);

            if (family == PlanEnvironmentFamily.SingleTargetBaseline)
            {
                // 基线族**应当**与基线相同——它是参照，不是一份独立证据。
                Assert.NotNull(sameness);
                continue;
            }

            Assert.Null(sameness);
            distinct++;
        }

        // 至少有 4 个真正不同的环境族（基线 + 4）。
        Assert.Equal(PlanEnvironmentStarts.Families.Length - 1, distinct);
    }

    /// <summary>
    /// **结构确实不同：状态键与候选数都不同。**
    ///
    /// <para>
    /// 这一条排除"族根本没生效"这种可能——若造出来的状态与基线逐位相同，
    /// 那后面"读数相同"就没有任何意义（它只是同一个状态被算了五遍）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheFamiliesProduceStructurallyDifferentStates()
    {
        var baseline = Baseline(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var keys = new HashSet<long>();
        foreach (var family in PlanEnvironmentStarts.Families)
        {
            var state = Family(family, baseline);
            keys.Add(state.ComputeCheapKey());
        }

        Assert.Equal(PlanEnvironmentStarts.Families.Length, keys.Count);

        // 双目标族的候选数必须**多于**基线（多一个敌人就多一组带目标动作）。
        var baselineCount = kernel.CandidateActions(baseline, buffer, out _);
        var twoEnemies = Family(PlanEnvironmentFamily.TwoEnemies, baseline);
        var twoCount = kernel.CandidateActions(twoEnemies, buffer, out _);
        Assert.True(
            twoCount > baselineCount,
            $"the two-enemy family must offer more candidates ({twoCount}) than the baseline ({baselineCount})");
    }

    /// <summary>
    /// **主要发现：结构不同，读数相同。**
    ///
    /// <para>
    /// 实测（h=1800）：五族的**最优方案与分数完全相同**（`1040.0`，动作序列
    /// `[107, 36976, 3562]`），对贪心的差距同为 `160`。
    /// </para>
    /// <para>
    /// 原因是奖励模型对这些维度不敏感：阶段不改变收益；第二个敌人在单目标动作里不被用到；
    /// 义务窗口 `[+100, +5000)` 在 1800 视界内根本不会到期，因此不约束任何选择。
    /// </para>
    /// <para>
    /// <b>这条测试断言的是"相同"，因为那才是事实。</b> 若将来奖励模型开始对这些维度有反应，
    /// 它会变红——那时是一个**好消息**（说明分层变得有意义了），应当更新它并说明原因，
    /// 而不是把它改松。
    /// </para>
    /// </summary>
    [Fact]
    public void TheFamiliesAreStructurallyDifferentButNumericallyIdentical()
    {
        var baseline = Baseline(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        const long horizonMs = 1_800;

        var baseState = Family(PlanEnvironmentFamily.SingleTargetBaseline, baseline);
        var baseResult = PlanOracle.Solve(kernel, baseState, baseState.NowMs + horizonMs, PlanOracleLimits.Small, buffer);
        Assert.True(baseResult.OptimalityProven);

        var baseActions = baseResult.Steps.ToArray()
            .Where(step => !step.IsAdvance && !step.Action.IsWait)
            .Select(step => step.Action.ActionId)
            .ToArray();
        Assert.NotEmpty(baseActions);

        foreach (var family in PlanEnvironmentStarts.Families)
        {
            if (family == PlanEnvironmentFamily.SingleTargetBaseline)
                continue;

            var state = Family(family, baseline);
            var result = PlanOracle.Solve(kernel, state, state.NowMs + horizonMs, PlanOracleLimits.Small, buffer);

            // 仍然自证最优——分层没有靠放宽可证性换来的。
            Assert.True(result.OptimalityProven, $"{family}: must stay provable so its gap is meaningful");

            var actions = result.Steps.ToArray()
                .Where(step => !step.IsAdvance && !step.Action.IsWait)
                .Select(step => step.Action.ActionId)
                .ToArray();

            Assert.Equal(baseResult.Reward.Score, result.Reward.Score, 3);
            Assert.Equal(baseActions, actions);
        }
    }

    /// <summary>
    /// **义务族的那条义务在 1800 视界内不会到期**，所以它不约束选择——
    /// 这正是"读数相同"的一个具体成因，值得单独钉住。
    ///
    /// <para>
    /// 它同时挡住一种很自然的误读："义务族没生效"。实际是**窗口位置**让它不生效：
    /// 起点 `NowMs=0`、窗口 `[100, 5000)`、视界 `1800`，窗口末端远在视界之外。
    /// </para>
    /// </summary>
    [Fact]
    public void TheObligationFamilyWindowFallsOutsideTheEvaluatedHorizon()
    {
        var baseline = Baseline(out _);
        var state = Family(PlanEnvironmentFamily.WithObligation, baseline);

        Assert.Equal(1, state.ObligationCount);
        var slot = state.Obligations[0];
        Assert.Equal(PlanConstraintKind.TargetObligation, slot.Kind);
        // 窗口末端晚于评测视界 ⇒ 这个义务在 h=1800 内不可能到期，也就不影响最优选择。
        Assert.True(
            slot.EndMs > state.NowMs + 1_800,
            $"the obligation window must extend past the evaluated horizon; got end={slot.EndMs}");
    }

    /// <summary>
    /// **未定义的族必须抛**，不是静默返回基线。
    /// </summary>
    [Fact]
    public void AnUnknownFamilyIsRejected()
    {
        var baseline = Baseline(out _);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => PlanEnvironmentStarts.Make((PlanEnvironmentFamily)200, baseline, PlanTargetId.For(8UL, 1), 4_000));
    }

    /// <summary>
    /// **双目标族缺第二身份必须抛**——静默跳过会让这一族退化成基线副本。
    /// </summary>
    [Fact]
    public void TheTwoEnemyFamilyRequiresASecondIdentity()
    {
        var baseline = Baseline(out _);
        Assert.Throws<ArgumentException>(
            () => PlanEnvironmentStarts.Make(
                PlanEnvironmentFamily.TwoEnemies, baseline, PlanTargetId.None, 4_000));
    }
}
