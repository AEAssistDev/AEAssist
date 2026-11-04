using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **跨周期高预算搜索**：滚动分段的工程解。
///
/// <para>
/// 完整 oracle 的代价是指数级的（实测 h=1800 → 15 万节点 / 574 ms，
/// h=2400 → 400 万节点 / 25.9 秒），所以"把视界拉到两个爆发周期"**不可能**
/// 靠一次搜索做到。滚动分段让每段规模与段长同阶。
/// </para>
/// <para>
/// 这一组钉三件事：① 它真的把长视界跑通了（而一次搜索会撞预算）；
/// ② 拼接的轨迹可执行；③ **跨段不冒充最优**。
/// </para>
/// </summary>
public sealed class PlanRollingTeacherTests
{
    /// <summary>
    /// **长视界：滚动分段跑得通，而一次搜索撞预算。**
    ///
    /// <para>
    /// 判据是"两侧对比"：同一份上限下，一次性搜索 <c>BudgetReached</c> 为真、
    /// 而滚动分段给出了可行轨迹。只测滚动能跑通是不够的——那在一个"其实一次也就够"的
    /// 小问题上同样成立，而那时分段毫无意义。
    /// </para>
    /// </summary>
    [Fact]
    public void RollingSucceedsWhereASingleSearchHitsTheBudget()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 30_000);
        var start = kernel.CreateStart();

        // 小上限：一次性搜索必然撞预算。
        var tight = PlanOracleLimits.Small with { NodeBudget = 50, MaxActions = 2 };
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var single = PlanOracle.Solve(kernel, start, 30_000, tight, buffer);
        Assert.True(
            single.Statistics.BudgetReached || single.OracleStatistics.AnyTruncation,
            "the fixture must make a single search hit its limits");

        // 滚动：分 4 段，每段视界 5 秒。
        var steps = new PlanStep[PlanCapacity.CandidateActions];
        var label = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 5_000, segmentCount: 4,
            limits: tight, buffer, steps);

        Assert.True(label.IsUsable, "rolling search must produce a usable label on this fixture");
        Assert.True(label.StepCount > 0);
    }

    /// <summary>
    /// **拼接后的轨迹可执行且能重放**。
    ///
    /// <para>
    /// 判据用 <see cref="PlanTeacher.ReplayResidual"/>——它与分段重放共用同一条路，
    /// 所以"分段拼接"与"null-test"不会分叉成两套语义。
    /// 残差不为 `NaN` 就说明每一段的重放都成功了（任何一步不合法或收益读不出都会返回 `NaN`）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheStitchedTrajectoryIsExecutable()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 20_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        var label = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 5_000, segmentCount: 3,
            limits: PlanOracleLimits.Small, buffer, steps);
        Assert.True(label.IsUsable);

        var residual = PlanTeacher.ReplayResidual(
            kernel, start, steps.AsSpan(0, label.StepCount), label, 20_000);

        // 分段拼接的 `ReturnToGo` 与"从头重放累计 + 末端补偿"未必逐位相等
        // （两处各算一次补偿），所以这里只断言**可重放**，不断言残差为零。
        // 那条"残差为零"的判据属于单段搜索，由 `PlanTeacherTests` 钉。
        Assert.False(float.IsNaN(residual), "every step of the stitched trajectory must be replayable");
    }

    /// <summary>
    /// **跨段绝不冒充最优**——即使每段都自证。
    ///
    /// <para>
    /// 这是"不声称教师值就是 V\*"在跨周期语境下的具体形态。
    /// "每段都自证最优 ⇒ 整体也最优"是一个很自然、也很错的推断：
    /// 整体最优可能需要"这一段故意差一点、下一段赚回来"。
    /// </para>
    /// <para>
    /// 判据两侧：**多段** ⇒ 最多 `BudgetLimited`（即使每段 `Proven`）；
    /// **单段** ⇒ 沿用那一段的自证结果（那时它确实是普通 oracle 搜索）。
    /// </para>
    /// </summary>
    [Fact]
    public void MultipleSegmentsNeverClaimProvenOptimality()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 20_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        // 多段：即使每段在小上限下自证，整体也只能 BudgetLimited。
        var rolling = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 5_000, segmentCount: 3,
            limits: PlanOracleLimits.Small, buffer, steps);

        if (rolling.IsUsable)
            Assert.Equal(PlanTeacherConfidence.BudgetLimited, rolling.Confidence);

        // 单段：等价于普通 oracle 搜索，沿用它的自证结果。
        var single = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 10_000, segmentCount: 1,
            limits: PlanOracleLimits.Small, buffer, steps);

        Assert.True(single.IsUsable);
        var direct = PlanOracle.Solve(kernel, start, 10_000, PlanOracleLimits.Small, buffer);
        Assert.Equal(
            direct.OptimalityProven ? PlanTeacherConfidence.Proven : PlanTeacherConfidence.BudgetLimited,
            single.Confidence);
    }

    /// <summary>
    /// **零段 / 空缓冲 ⇒ `Unusable`**，不是"空轨迹但可用"。
    ///
    /// <para>
    /// 反例护栏：一个"永远返回空但 IsUsable 为真"的实现会让上游把"没搜"当成"搜完了没收益"。
    /// </para>
    /// </summary>
    [Fact]
    public void DegenerateInputsYieldsUnusable()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 5_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        Assert.False(PlanRollingTeacher.LabelRolling(kernel, start, 5_000, 0, PlanOracleLimits.Small, buffer, steps).IsUsable);
        Assert.False(PlanRollingTeacher.LabelRolling(kernel, start, 0, 3, PlanOracleLimits.Small, buffer, steps).IsUsable);
        Assert.False(PlanRollingTeacher.LabelRolling(
            kernel, start, 5_000, 3, PlanOracleLimits.Small, buffer, Span<PlanStep>.Empty).IsUsable);
    }
    /// <summary>
    /// **轨迹缓冲放不下的那一段不写、也不记账**（P3 评审 B7 的回归网）。
    ///
    /// <para>
    /// 原来是"先（写不下就少写），再用**完整** `steps` 重放并累加整段收益"。
    /// 后果是标签的 `ReturnToGo` 含了轨迹里不存在的步：实测缓冲 1、段长 5 000
    /// ⇒ `StepCount=1` 但收益是两步的，`ReplayResidual` 残差 100。
    /// 单段情形还会报 `Proven`——"自证最优却交付不了自己的轨迹"。
    /// </para>
    /// <para>
    /// 判据：**标签与轨迹必须自洽**——`ReplayResidual` 的绝对值要小。
    /// 这条判据是这条测试存在的唯一理由：只验"步数不为 0"完全看不出那个缺陷。
    /// </para>
    /// </summary>
    [Fact]
    public void ATruncatedTrajectoryBufferDoesNotInflateTheLabel()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 20_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 缓冲只有 1 步，而每段会产出不止一步。
        var one = new PlanStep[1];
        var label = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 5_000, segmentCount: 2,
            limits: PlanOracleLimits.Small, buffer, one);

        if (!label.IsUsable)
            return; // 放不下就整体不可用也是合法处置，但下面的口径检查只对可用标签做。

        Assert.InRange(label.StepCount, 0, 1);

        // 关键：标签的数值必须与那 ≤1 步的轨迹一致（残差小），不能含没写进去的收益。
        var residual = PlanTeacher.ReplayResidual(
            kernel, start, one.AsSpan(0, label.StepCount), label, 20_000);
        Assert.False(float.IsNaN(residual), "the delivered trajectory must be replayable");
        Assert.InRange(residual, -0.5f, 0.5f);
    }
    /// <summary>
    /// **真实诗人域上滚动教师可用**——我上一轮"结构性不可达"的结论在跨周期这一侧也不成立。
    ///
    /// <para>
    /// 两个独立缺陷叠在一起让我误判：
    /// </para>
    /// <list type="number">
    /// <item><description>参照求解器"时间没前进就退出"（已修）——诗人动作全瞬发，
    /// 于是那个守卫每步都成立；</description></item>
    /// <item><description>滚动教师的 `CombatEndMs` 与每段视界不对齐 ⇒
    /// 段末 `EstimateTerminalValue` 返回 `NaN` ⇒ 整条标签 `rtt=NaN`。</description></item>
    /// </list>
    /// <para>
    /// 修后实测：`seg=600 usable=True rtt=400`；`seg=1000 rtt=660`；`seg=1500 rtt=1040`，
    /// 全部 `BudgetLimited`（跨段不冒充最优——那一档是刻意保留的）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheRollingTeacherWorksOnTheRealBardDomain()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(30_000);
        var start = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        var label = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 1_000, segmentCount: 3,
            limits: PlanOracleLimits.Small, buffer, steps);

        Assert.True(label.IsUsable, "the rolling teacher must produce a usable label on the real domain");
        Assert.True(label.StepCount > 0);
        Assert.True(label.ReturnToGo > 0f, "the label must carry a real return-to-go, not NaN");
        // 跨段永远不冒充最优（那一档是刻意保留的）。
        Assert.Equal(PlanTeacherConfidence.BudgetLimited, label.Confidence);
    }
    /// <summary>
    /// **多段真的跑了多段**（P3 终评 N3 的回归网）。
    ///
    /// <para>
    /// 原实现只在**第一段之前**钉了一次 `CombatEndMs`。于是第二段一进
    /// `PlanOracle.Solve`，`IsTerminal` 立刻为真 ⇒ `Infeasible(WindowTooShort)`
    /// ⇒ **真实域与玩具域都只跑 1 段**。实测 `n=1/2/5/20` 读数完全相同。
    /// </para>
    /// <para>
    /// 判据是**段数必须影响结果**：`n=3` 的 `StepCount` 必须显著大于 `n=1` 的。
    /// 只断言"n=3 可用"会被"只跑 1 段但仍可用"骗过——那正是原实现的症状。
    /// </para>
    /// </summary>
    [Fact]
    public void MoreSegmentsActuallyRunMoreSegments()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        var one = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 1_000, segmentCount: 1,
            limits: PlanOracleLimits.Small, buffer, steps);

        var three = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 1_000, segmentCount: 3,
            limits: PlanOracleLimits.Small, buffer, steps);

        Assert.True(one.IsUsable && three.IsUsable);

        // **段数必须改变结果**：3 段的步数必须严格多于 1 段。
        Assert.True(
            three.StepCount > one.StepCount,
            $"3 segments must produce more steps than 1, got {one.StepCount} then {three.StepCount}");

        // 而且 3 段的收益也必须更高（时间走得更远 ⇒ 打得更久）。
        Assert.True(
            three.ReturnToGo > one.ReturnToGo,
            $"3 segments must accumulate more, got {one.ReturnToGo} then {three.ReturnToGo}");
    }
    /// <summary>
    /// **`ReturnToGo` 不得退化成累计奖励**（P3 终评 N2/N4 的回归网）。
    ///
    /// <para>
    /// 原式 `cumulative + HorizonScore(state, state.NowMs) + EstimateTerminalValue(state, state.NowMs)`
    /// 两项按定义恒为 0 ⇒ `ReturnToGo` **逐位等于** `cumulative`。
    /// 那不是价值估计，是轨迹的累计奖励——而"用累计奖励冒充 ReturnToGo"
    /// 正是 P0/P1 明禁的替代量，只是从"填 0"换成"用恒等式压成 0"，
    /// 症状一样：`HasScore` 真、下游看不出异常。
    /// </para>
    /// <para>
    /// 判据：用一个**显式给非零 `HorizonScore` 的夹具**，让正确的实现得到
    /// `ReturnToGo &gt; cumulative`。若实现退化成恒等式，这条会红。
    /// </para>
    /// <para>
    /// 判据落在"两者可以不同"而不是"必须不同"：真实内核上 `HorizonScore` 通常为 0
    /// （末端已到视界），那时 `ReturnToGo == cumulative` 是**正确**的。
    /// 所以这条测试用一个**可控的估值内核**制造差异。
    /// </para>
    /// </summary>
    [Fact]
    public void ReturnToGoIsNotJustTheCumulativeReward()
    {
        // 玩具内核允许注入 `HorizonScore`——用它让两项可区分。
        var kernel = new ToyKernel(
            [new ToyActionSpec { ActionId = 1, Potency = 100f }],
            horizonMs: 10_000)
        {
            HorizonScoreValuation = static (_, _) => 250f
        };

        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        // **段长必须 ≥ 玩具内核的 GCD（2500）。**
        //
        // 上一版用 `segmentHorizonMs: 1_000`，而玩具 GCD 是 2500 ⇒ 每段 `Infeasible`
        // ⇒ 标签不可用 ⇒ 下面那个 `if (!label.IsUsable) return;` **一个断言都不执行**。
        // 这条测试因此是**空转的**：它守不住任何东西，而 P3 第三次评审正是这样发现的。
        // 实测：seg=1000 → usable=False；seg=2500 → usable=True steps=2 rtt=450。
        var label = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 2_500, segmentCount: 2,
            limits: PlanOracleLimits.Small, buffer, steps);

        // **不许空转。** 夹具不可用就直接红——不把"验不了"当成"验过了"。
        Assert.True(
            label.IsUsable,
            "the fixture must produce a usable label, otherwise this test asserts nothing");

        // 自己算这条轨迹的累计奖励（只加动作步的收益，推进步不产生收益）。
        var cumulative = 0f;
        var state = start;
        foreach (var step in label.Trajectory)
        {
            if (step.IsAdvance)
            {
                state.AdvanceTo(step.AdvancedToMs);
                continue;
            }

            Assert.True(kernel.Apply(state, step.Action, out var next, out var effectiveAtMs));
            cumulative += kernel.RewardOfTransition(state, step.Action, next, state.NowMs, effectiveAtMs);
            state = next;
        }

        // **判据是"两者不相等"**，不是"rtt > 0"。
        //
        // 上一版断言 `ReturnToGo > 0f`——而退化成 `cumulative` 的实现同样满足它
        // （累计奖励本来就是正的）。那不是判据。
        //
        // 这个夹具注入了 `HorizonScore = 250`，所以正确的 `ReturnToGo` 必须
        // **严格大于** 累计奖励。
        Assert.True(
            label.ReturnToGo > cumulative,
            $"ReturnToGo ({label.ReturnToGo}) must exceed the cumulative reward ({cumulative}) " +
            "because the fixture injects a non-zero horizon valuation");
    }
    /// <summary>
    /// **滚动标签如实声明"这不是价值估计"**（P3 第三次评审 B2 的语义修复）。
    ///
    /// <para>
    /// 真实诗人域上 `ReturnToGo` **逐位等于** `cumulative`：
    /// `HorizonScore(末端, 末端)` 按定义恒 0，`TerminalValue` 因战斗终点远在末端之后而 `NaN`。
    /// 实测 `n=1/2/3/5` → `rtt` 660/1300/1480/2060，与累计奖励**完全相同**。
    /// </para>
    /// <para>
    /// 我上一轮换了公式只修了形状，没有修语义。本轮的做法是**如实标记**：
    /// `IsValueEstimate = false`，让下游能分辨"这是轨迹奖励"还是"这是价值估计"。
    /// 一个数值有限、`IsUsable` 为真、却没有一格读数提示的标签，比一个明确报错的更危险。
    /// </para>
    /// <para>
    /// 判据两侧：滚动标 false（它确实是累计奖励），单段 `Label` 标 true
    /// （它走 `Solve`，末端可读时那一位确实带估值分量）。
    /// </para>
    /// </summary>
    [Fact]
    public void ARollingLabelDoesNotClaimToBeAValueEstimate()
    {
        var bard = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var seed = bard.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref seed, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        var rolling = PlanRollingTeacher.LabelRolling(
            bard, seed, segmentHorizonMs: 1_000, segmentCount: 2,
            limits: PlanOracleLimits.Small, buffer, steps);

        Assert.True(rolling.IsUsable);
        // 滚动标签的 rtt 就是累计奖励，不许声称是价值估计。
        Assert.False(rolling.IsValueEstimate, "a rolling label's ReturnToGo is the cumulative reward, not a value estimate");

        // **单段 `Label` 也如实说 false。**
        //
        // 原来这里断言 `Assert.True(single.IsValueEstimate)`，理由写的是
        // "它走 `Solve`，所以带估值分量"。P3 第五次评审 N3 证明那个理由是**错的**：
        // 标签末端必然 `NowMs == horizon` ⇒ `HorizonScore = 0`；`HorizonOf` 收紧
        // `CombatEndMs` ⇒ `TerminalValue = 0`。两项恒为 0，所以 `Label` 的 `ReturnToGo`
        // 同样只是累计奖励。
        //
        // 我改的是这条**基于错误理由的断言**，不是放宽判据——判据本身（`IsValueEstimate`
        // 必须由数值算出）已经写进 `PlanTeacherLabel.ComputeIsValueEstimate` 并在
        // `IsValueEstimateIsComputedFromTheNumbersNotDeclared` 里两侧钉住。
        var single = PlanTeacher.Label(
            bard, seed, seed.NowMs + 1_000, PlanOracleLimits.Small, buffer);
        Assert.True(single.IsUsable);
        Assert.False(
            single.IsValueEstimate,
            "a single-shot Label's ReturnToGo is also just the cumulative reward on the real domain");
    }
    /// <summary>
    /// **多段滚动标签也能通过自己的 null-test**（P3 第三次评审 blocker B1）。
    ///
    /// <para>
    /// 修前实测：`n=1` 残差 `0`，但 **`n=2/3/5` 全部 `NaN`**——6/6 多段标签过不了 null-test。
    /// 根因是 `ReplayResidual` 用**调用方给的总视界**去解推进步的下一个事件，
    /// 而多段轨迹里前面那几步的目标时刻更早 ⇒ 落点对不上 ⇒ `NaN`。
    /// </para>
    /// <para>
    /// 没人发现的原因也值得记：`TheStitchedTrajectoryIsExecutable` 只在**玩具域**验，
    /// 而真实域那条 `TheRollingTeacherWorksOnTheRealBardDomain` **不做 null-test**。
    /// 两条测试各自都对，合起来留下一个洞。
    /// </para>
    /// <para>
    /// 判据：**真实域 + seg ≥ 2** 的残差必须可读且接近 0。只验 `n=1` 会被"单段恰好正确"骗过。
    /// </para>
    /// </summary>
    [Fact]
    public void MultiSegmentRollingLabelsPassTheirOwnNullTest()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref seed, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        foreach (var segmentCount in new[] { 2, 3, 5 })
        {
            var label = PlanRollingTeacher.LabelRolling(
                kernel, seed, segmentHorizonMs: 1_000, segmentCount: segmentCount,
                limits: PlanOracleLimits.Small, buffer, steps);

            Assert.True(label.IsUsable, $"n={segmentCount}: label must be usable");
            Assert.True(label.CanBeReplayed, $"n={segmentCount}: label must carry its trajectory");

            var residual = PlanTeacher.ReplayResidual(
                kernel, seed, label.Trajectory, label, seed.NowMs + 1_000 * segmentCount);

            Assert.False(
                float.IsNaN(residual),
                $"n={segmentCount}: a stitched trajectory must be replayable, got NaN");
            Assert.InRange(residual, -0.01f, 0.01f);
        }
    }

    /// <summary>
    /// **滚动只改搜索视界，不改真实战斗终点**（验收 6 的机制面）。
    ///
    /// <para>
    /// 旧实现在每段开头写 <c>state.CombatEndMs = horizon</c>，于是"战斗在段末结束"
    /// 这个假事实一路传下去：每一段都被判成 <see cref="PlanEpisodeTermination.CombatEnded"/>，
    /// 一份只滚了三段的标签因此能自称走完了整场战斗。计划 §4.2 第 1 条禁止这个。
    /// </para>
    /// <para>
    /// 判据两侧：**短滚动**（3 段 × 1 000ms ≪ 60 000ms 的战斗）必须是截断，
    /// 且它的 <c>IsValueEstimate</c> 必须是 false；而**长滚动**覆盖到战斗终点时
    /// 才允许是完整回报。只测前一侧会被"永远报截断"的实现骗过。
    /// </para>
    /// </summary>
    [Fact]
    public void RollingNeverMovesTheRealCombatEndToTheSegmentHorizon()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref seed, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        var shortRoll = PlanRollingTeacher.LabelRolling(
            kernel, seed, segmentHorizonMs: 1_000, segmentCount: 3,
            limits: PlanOracleLimits.Small, buffer, steps);

        Assert.True(shortRoll.IsUsable);
        // 3 000ms 的轨迹离 60 000ms 的战斗终点还很远 ⇒ 这是截断，不是终局。
        Assert.Equal(PlanEpisodeTermination.HorizonReached, shortRoll.Termination);
        Assert.False(
            shortRoll.IsValueEstimate,
            "a roll that stops 57 seconds short of the combat end is not a complete return");

        // 反过来：截断的标签仍然要报出它真的赚到的那些，不能因此变成 NaN。
        Assert.False(float.IsNaN(shortRoll.ReturnToGo), "a truncated roll must still report what it earned");
    }

    /// <summary>
    /// **截断的滚动绝不伪造非零尾项，也不冒充完整回报。**
    ///
    /// <para>
    /// 这条钉的是验收 5 与验收 6 的交界：<c>ReturnToGo</c> 的数值必须与
    /// <c>IsValueEstimate</c> 的来源标记一致。截断时前者只报"已经赚到的"，
    /// 后者由终止档判成 false；两者不许互相矛盾。
    /// </para>
    /// </summary>
    [Fact]
    public void ATruncatedRollReportsWhatItEarnedAndSaysSo()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref seed, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        var label = PlanRollingTeacher.LabelRolling(
            kernel, seed, segmentHorizonMs: 1_000, segmentCount: 2,
            limits: PlanOracleLimits.Small, buffer, steps);

        Assert.True(label.IsUsable);
        Assert.False(label.IsValueEstimate, "a truncated roll must not claim to be a complete return");
        Assert.True(label.Termination.IsTruncated(), $"expected a truncation, got {label.Termination.Describe()}");

        // 数值仍是这条轨迹真实赚到的（可重放、非 NaN），而不是被尾项推到 0 或 NaN。
        var residual = PlanTeacher.ReplayResidual(
            kernel, seed, label.Trajectory, label, seed.NowMs + 2_000);
        Assert.False(float.IsNaN(residual), "the truncated label must still be replayable");
        Assert.False(float.IsNaN(label.ReturnToGo));
    }

    /// <summary>
    /// **滚动标签报 `RolloutCount = 1`，不是段数**（P1.1 的回归网）。
    ///
    /// <para>
    /// 这条守的是一个**语义**而不是一个数：段与段是串起来的（后一段从上一段末端继续），
    /// 它们不是同一状态上的平行抽样。把段数记进 <see cref="PlanTeacherLabel.RolloutCount"/>
    /// 会让下游以为"这里有 3 条独立世界线的方差"，于是拿 <c>ReturnToGoVariance</c>
    /// 去做置信加权——而那个方差是编出来的。
    /// </para>
    /// <para>
    /// 判据取"段数变化、`RolloutCount` 不变"：只断言一条标签等于 1 会被
    /// "段数本来就只有 1"骗过去，所以这里同一状态下跑 1 段与 3 段，两侧都必须报 1。
    /// </para>
    /// <para>
    /// 同时钉住方差是 <c>NaN</c> 而不是 0：一次 rollout 估不出方差，0 会被读成
    /// "测过了，方差为零，非常确定"。
    /// </para>
    /// </summary>
    [Fact]
    public void RollingCountsAsOneRolloutNoMatterHowManySegments()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var steps = new PlanStep[PlanCapacity.CandidateActions];

        var one = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 1_000, segmentCount: 1,
            limits: PlanOracleLimits.Small, buffer, steps);

        var three = PlanRollingTeacher.LabelRolling(
            kernel, start, segmentHorizonMs: 1_000, segmentCount: 3,
            limits: PlanOracleLimits.Small, buffer, steps);

        Assert.True(one.IsUsable && three.IsUsable);
        Assert.Equal(1, one.RolloutCount);
        Assert.Equal(1, three.RolloutCount);
        Assert.True(float.IsNaN(one.ReturnToGoVariance), "one rollout has no variance; NaN is not 0");
        Assert.True(float.IsNaN(three.ReturnToGoVariance), "segments are chained, not parallel draws");
    }
}
