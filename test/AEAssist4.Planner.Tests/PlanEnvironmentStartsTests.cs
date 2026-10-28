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

    // **早结束族的终点必须落在评测视界（1800）之内**，否则 `HorizonOf` 会把它夹回去，
    // 那一族就按构造变成 no-op。实测：`+4000` ⇒ 读数与基线相同；`+1000` ⇒ 1040 掉到 660。
    private const long EarlyCombatEndOffsetMs = 1_000;

    private static PlannerState Family(
        PlanEnvironmentFamily family,
        in PlannerState baseline) =>
        PlanEnvironmentStarts.Make(
            family, baseline, PlanTargetId.For(8UL, 1), baseline.NowMs + EarlyCombatEndOffsetMs);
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
    /// <summary>
    /// **主要发现（按收紧后的夹具重测）：五族分成两类。**
    ///
    /// <para>
    /// 上一版这条测试断言"五族读数完全相同"。把两个 no-op 夹具收紧后，
    /// 那个断言**不再成立**，而分成两类才是真实情况：
    /// </para>
    /// <list type="bullet">
    /// <item><description>**收益不敏感**（`LatePhase`、`TwoEnemies`）：分数与方案与基线逐位相同；</description></item>
    /// <item><description>**约束/视界敏感**（`EarlyCombatEnd` 660 vs 1040、`WithObligation` `Infeasible`）：
    /// 一旦夹具咬住，读数立刻改变。</description></item>
    /// </list>
    /// <para>
    /// 这个区分是评审指出的：我原先把五族说成同一个原因，其中两族其实只是**参数太松**。
    /// "这个维度不在建模范围里"与"这个参数恰好是松的"是两回事，前者是建模结论，后者是夹具缺陷。
    /// </para>
    /// </summary>
    [Fact]
    public void TheFamiliesSplitIntoRewardInsensitiveAndConstraintSensitive()
    {
        var baseline = Baseline(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        const long horizonMs = 1_800;

        var baseState = Family(PlanEnvironmentFamily.SingleTargetBaseline, baseline);
        var baseResult = PlanOracle.Solve(kernel, baseState, baseState.NowMs + horizonMs, PlanOracleLimits.Small, buffer);
        Assert.True(baseResult.OptimalityProven);

        // 收益不敏感的两族：读数与基线完全相同。
        foreach (var family in new[] { PlanEnvironmentFamily.LatePhase, PlanEnvironmentFamily.TwoEnemies })
        {
            var state = Family(family, baseline);
            var result = PlanOracle.Solve(kernel, state, state.NowMs + horizonMs, PlanOracleLimits.Small, buffer);
            Assert.True(result.OptimalityProven, $"{family}: must stay provable");
            Assert.Equal(
                baseResult.Reward.Score, result.Reward.Score, 3);
        }

        // 约束/视界敏感的两族：读数必须**不同**（否则夹具又退化成 no-op）。
        var early = Family(PlanEnvironmentFamily.EarlyCombatEnd, baseline);
        var earlyResult = PlanOracle.Solve(kernel, early, early.NowMs + horizonMs, PlanOracleLimits.Small, buffer);
        Assert.True(earlyResult.OptimalityProven, "EarlyCombatEnd: must stay provable");
        Assert.True(
            Math.Abs(earlyResult.Reward.Score - baseResult.Reward.Score) > 0.01f,
            $"EarlyCombatEnd must change the reading; got {earlyResult.Reward.Score} vs {baseResult.Reward.Score}");

        var obligation = Family(PlanEnvironmentFamily.WithObligation, baseline);
        var obligationResult = PlanOracle.Solve(
            kernel, obligation, obligation.NowMs + horizonMs, PlanOracleLimits.Small, buffer);
        Assert.NotEqual(PlanResultStatus.Feasible, obligationResult.Status);
    }

    /// <summary>
    /// **义务族的窗口必须真的咬住**——这是一次自我纠正的产物。
    ///
    /// <para>
    /// 上一版用 `[+100,+5000)` 并断言"窗口末端晚于视界 ⇒ 不会到期 ⇒ 不约束选择"。
    /// 那两句话都错：
    /// </para>
    /// <list type="number">
    /// <item><description>窗口**起点在视界内**（+100），所以"不会到期"并不等于"不生效"；</description></item>
    /// <item><description>"末端晚于视界"根本**推不出**"不约束选择"——实测同一族在 `[100,300)` 下直接
    /// <c>Infeasible</c>，说明它**能**硬绑住。</description></item>
    /// </list>
    /// <para>
    /// 现在窗口收紧到 `[+100,+300)`，于是这一族真的约束选择，
    /// 而"义务维度有没有影响"成为一个可回答的问题（实测：`Infeasible`）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheObligationFamilyWindowIsTightEnoughToBind()
    {
        var baseline = Baseline(out var kernel);
        var state = Family(PlanEnvironmentFamily.WithObligation, baseline);

        Assert.Equal(1, state.ObligationCount);
        var slot = state.Obligations[0];
        Assert.Equal(PlanConstraintKind.TargetObligation, slot.Kind);

        // 窗口必须**整段落在视界内**（否则它不可能是"能咬住"的那个成因）。
        Assert.True(
            slot.EndMs <= state.NowMs + 1_800,
            $"the obligation window must close inside the horizon so it can bind; got end={slot.EndMs}");

        // 而且它**真的**改变了可行性或分数——这正是"能咬住"的可执行判据。
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var withObligation = PlanOracle.Solve(kernel, state, state.NowMs + 1_800, PlanOracleLimits.Small, buffer);
        var plain = PlanOracle.Solve(kernel, baseline, baseline.NowMs + 1_800, PlanOracleLimits.Small, buffer);

        var differs = withObligation.Status != plain.Status
            || Math.Abs(withObligation.Reward.Score - plain.Reward.Score) > 0.01f;
        Assert.True(differs, "a tightening that changes nothing would be another no-op fixture");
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
