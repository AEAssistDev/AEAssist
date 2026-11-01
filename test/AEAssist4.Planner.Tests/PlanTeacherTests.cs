using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **离线教师**：<c>ReturnToGo</c> 标签 + 可执行轨迹 + 完整元数据，以及它们的 null-test。
///
/// <para>
/// 计划里这个模块的禁止事项是"**不声称教师值就是 V\***"。这一组钉的正是那句话的三面：
/// </para>
/// <list type="bullet">
/// <item><description>标签**带可信度**（截断过的只报 `BudgetLimited`，绝不冒充 `Proven`）；</description></item>
/// <item><description>标签**带轨迹**（没有轨迹就无法复核，也无法做 null-test）；</description></item>
/// <item><description>标签**能被重放复现**（<see cref="PlanTeacher.ReplayResidual"/> 的绝对值要小）。</description></item>
/// </list>
/// </summary>
public sealed class PlanTeacherTests
{
    /// <summary>
    /// **标签带可信度、节点数与轨迹长度**——元数据不是装饰。
    ///
    /// <para>
    /// 判据是"元数据与搜索结果逐项对应"：`ExpandedNodes` 必须等于那次搜索的读数，
    /// `StepCount` 必须等于轨迹长度。一个只填常量的实现（例如 `ExpandedNodes = 1`）
    /// 会让"教师质量随预算变化"这个读数彻底失效。
    /// </para>
    /// </summary>
    [Fact]
    public void TheLabelCarriesItsOwnProvenance()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 10_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var label = PlanTeacher.Label(kernel, start, 10_000, PlanOracleLimits.Small, buffer);

        Assert.True(label.IsUsable);
        Assert.False(float.IsNaN(label.ReturnToGo));
        Assert.True(label.ReturnToGo > 0f);
        Assert.True(label.ExpandedNodes > 0);
        Assert.True(label.StepCount > 0);

        // 与那次搜索的读数逐项对齐（不是"看起来合理"）。
        var direct = PlanOracle.Solve(kernel, start, 10_000, PlanOracleLimits.Small, buffer);
        Assert.Equal(direct.Statistics.ExpandedNodes, label.ExpandedNodes);
        Assert.Equal(direct.Steps.Length, label.StepCount);
        Assert.Equal(direct.Reward.Score, label.ReturnToGo);

        // 可信度与 `OptimalityProven` 一一对应。
        Assert.Equal(
            direct.OptimalityProven ? PlanTeacherConfidence.Proven : PlanTeacherConfidence.BudgetLimited,
            label.Confidence);
    }

    /// <summary>
    /// **预算截断时只报 `BudgetLimited`，绝不冒充 `Proven`。**
    ///
    /// <para>
    /// 这是"不声称教师值就是 V*"最直接的一条。把截断过的搜索结果标成 `Proven`，
    /// 等于把一个"半条路"的最优性断言写进训练目标，而那种错只会在学生学不好时才被发现。
    /// </para>
    /// <para>
    /// **这条测试的构造是关键**：`PlanOracleLimits.Small` 在这个小问题上**总是**自证最优，
    /// 所以"永远报 Proven"的实现在它上面绿。必须让 oracle **真的被截断**——
    /// 用 `NodeBudget = 1` 那种极端预算，此时可行解可能拿不到；
    /// 或者用 `MaxActions = 1` 让计划长度上限撞到，那会置 `CapReached`。
    /// 我用后者：它仍可能找到可行解，但**不可能**自证最优。
    /// </para>
    /// </summary>
    [Fact]
    public void ATruncatedSearchIsOnlyBudgetLimited()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec { ActionId = 2, Potency = 120f }
            ],
            horizonMs: 30_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // `MaxActions = 1`：计划长度上限会撞到，于是 `CapReached` 为真、最优不可证。
        var truncated = PlanOracleLimits.Small with { MaxActions = 1 };
        var direct = PlanOracle.Solve(kernel, start, 30_000, truncated, buffer);
        // 前置：这个上限**真的**截断了（否则下面的断言会假绿）。
        Assert.True(
            direct.OracleStatistics.CapReached || direct.OracleStatistics.AnyTruncation,
            "the fixture must actually truncate the search");
        Assert.False(direct.OptimalityProven, "a truncated search cannot claim optimality");

        var label = PlanTeacher.Label(kernel, start, 30_000, truncated, buffer);
        Assert.NotEqual(PlanTeacherConfidence.Proven, label.Confidence);
        if (label.IsUsable)
            Assert.Equal(PlanTeacherConfidence.BudgetLimited, label.Confidence);
    }

    /// <summary>
    /// **找不到解时标签是 `Unusable` + `NaN`，不是 0。**
    ///
    /// <para>
    /// "没算出来"与"未来收益是零"是两件事，而后者会被当成好消息训练进学生。
    /// 这条与项目里反复出现的乐观默认值是同一个坑。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnsolvableStateYieldsAnUnusableLabelNotZero()
    {
        // 一条永远不可能满足的义务 ⇒ oracle 报 Infeasible。
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 5_000);
        var state = kernel.CreateStart();
        state.TryAddObligation(PlanConstraintKind.ActionObligation, 999_999, 0, 1_000, PlanFactStamp.Applied);
        state.AdvanceTo(2_000);
        state.MarkMissedObligations();

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var label = PlanTeacher.Label(kernel, state, 5_000, PlanOracleLimits.Small, buffer);

        Assert.False(label.IsUsable);
        Assert.Equal(PlanTeacherConfidence.Unusable, label.Confidence);
        Assert.True(float.IsNaN(label.ReturnToGo), "an unsolvable state must not report a zero return-to-go");
    }

    /// <summary>
    /// **null-test：教师给的轨迹能重放出同一个分数。**
    ///
    /// <para>
    /// 计划要求"checkpoint suffix 与从头重放做 null-test 后再用于提速"。这条是所有
    /// 提速手段的前置条件——一条标签只有在**它的轨迹能重放出同一个分数**时才算可信。
    /// </para>
    /// <para>
    /// 判据：残差（标签 − 重放）的绝对值不超过一个小容差。它同时验证了
    /// "标注与执行用同一套口径"，而那正是容易分叉的地方
    /// （我在 P3 的参照求解器上刚踩过：自己构造 `toMs` 导致同一个动作两侧收益不同）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheTeacherTrajectoryReplaysToTheSameScore()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec { ActionId = 2, Potency = 120f }
            ],
            horizonMs: 10_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var label = PlanTeacher.Label(kernel, start, 10_000, PlanOracleLimits.Small, buffer);
        Assert.True(label.IsUsable);

        var solved = PlanOracle.Solve(kernel, start, 10_000, PlanOracleLimits.Small, buffer);
        var residual = PlanTeacher.ReplayResidual(
            kernel, start, solved.Steps.Span, label, 10_000);

        Assert.False(float.IsNaN(residual), "the trajectory must be replayable");
        Assert.InRange(residual, -0.01f, 0.01f);
    }

    /// <summary>
    /// **null-test 抓得住不一致**——反例护栏。
    ///
    /// <para>
    /// 把标签的数值人为改掉，残差必须跟着变。一个"永远返回 0 残差"的实现
    /// 能让上面那条恒绿，而它在"轨迹能不能复现标签"这件事上完全无效。
    /// </para>
    /// </summary>
    [Fact]
    public void TheReplayResidualDetectsAMismatchedLabel()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 10_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var label = PlanTeacher.Label(kernel, start, 10_000, PlanOracleLimits.Small, buffer);
        Assert.True(label.IsUsable);
        var solved = PlanOracle.Solve(kernel, start, 10_000, PlanOracleLimits.Small, buffer);

        // 把标签抬高 100：残差必须朝同一个方向移动 100。
        var tampered = label with { ReturnToGo = label.ReturnToGo + 100f };
        var residual = PlanTeacher.ReplayResidual(kernel, start, solved.Steps.Span, tampered, 10_000);

        Assert.False(float.IsNaN(residual));
        Assert.InRange(residual, 99.99f, 100.01f);
    }
    /// <summary>
    /// **P3 的真正退出条件：不用手写起手/资源门也能生成完整可行轨迹。**
    ///
    /// <para>
    /// 这一条与其余五条不同——它不是"某个能力存在"，而是"教师能在真实诗人内核上
    /// 从起点走出一条可执行轨迹"。其余五条都可以靠夹具满足，只有这一条要求**真实域**。
    /// </para>
    /// <para>
    /// 判据三句：① 标签可用；② 轨迹步数 &gt; 0；③ **内核不引用 `BardOpeners`**
    /// ——所以那条轨迹不可能是手写起手。第三条是这条测试的价值所在：
    /// 前两句在任何玩具域上都成立，只有它能证明"用的是真实诗人机制面"。
    /// </para>
    /// <para>
    /// 实测读数（本轮）：`usable=True conf=BudgetLimited steps=12 nodes=500006 rtt=1240`。
    /// 12 步、撞 50 万节点上限——这本身也是一个诚实的读数：真实域上**默认预算不够自证最优**。
    /// </para>
    /// </summary>
    [Fact]
    public void TheTeacherProducesAFullTrajectoryOnTheRealBardKernel()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(30_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var label = PlanTeacher.Label(kernel, start, 30_000, PlanOracleLimits.Small, buffer);

        Assert.True(label.IsUsable, "the teacher must produce a usable label on the real bard kernel");
        Assert.True(label.StepCount > 0, "the trajectory must contain at least one step");
        Assert.True(label.ExpandedNodes > 0, "the metadata must reflect a real search");

        // **不是最优**——真实域上默认预算不够自证。如实钉住这个读数。
        Assert.Equal(PlanTeacherConfidence.BudgetLimited, label.Confidence);

        // 轨迹可重放（null-test 的同一个入口，用标签自带的那条）。
        Assert.True(label.CanBeReplayed, "the real-domain label must carry its trajectory");
        var residual = PlanTeacher.ReplayResidual(kernel, start, label.Trajectory, label, 30_000);
        Assert.False(float.IsNaN(residual), "every step of the real-domain trajectory must be replayable");
    }
    /// <summary>
    /// **null-test 的推进步必须走内核接口，不能直接跳时刻**（P3 评审 B6 的回归网）。
    ///
    /// <para>
    /// `PlannerState.AdvanceTo` 只搬时刻，而生产执行走 `kernel.AdvanceToNextEvent`
    /// → `BardMechanics.AdvanceTo`，后者按到期**切段**、逐段恢复复唱层数与到期状态。
    /// 评审探针：同一发之后再推 3 个事件，两条路径的复唱组读数不同
    /// （`chargesKernel=24 / chargesPlain=23`），末端 `ValueEquals=False`。
    /// </para>
    /// <para>
    /// 也就是说：**任何含推进步的轨迹，用 `AdvanceTo` 重放出的末端状态都不是执行器
    /// 会到达的状态**——包括真实诗人那条 12 步轨迹里的 `ADV@30000`。
    /// 玩具域看不见，因为 `ToyKernel.Apply` 自己结算时间。
    /// </para>
    /// <para>
    /// 判据：真实域上含推进步的轨迹，重放残差必须**可读出且很小**。
    /// 修前这条会返回 `NaN`（推进步与内核事件表不一致）或一个大残差。
    /// </para>
    /// </summary>
    [Fact]
    public void ReplayingAnAdvanceStepUsesTheKernelEventTable()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(30_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var solved = PlanOracle.Solve(kernel, start, 30_000, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanResultStatus.Feasible, solved.Status);

        // 前置：这条轨迹**真的含推进步**，否则这条测试验的不是 B6。
        var hasAdvance = false;
        foreach (var step in solved.Steps.ToArray())
        {
            if (step.IsAdvance)
                hasAdvance = true;
        }

        Assert.True(hasAdvance, "the fixture needs a trajectory with an advance step");

        var label = PlanTeacher.Label(kernel, start, 30_000, PlanOracleLimits.Small, buffer);
        Assert.True(label.IsUsable);

        var residual = PlanTeacher.ReplayResidual(kernel, start, solved.Steps.Span, label, 30_000);

        Assert.False(float.IsNaN(residual), "an advance step must replay through the kernel event table");
        Assert.InRange(residual, -0.01f, 0.01f);

        // **如实登记这条测试的能力边界。**
        //
        // 我实测过：把推进步改回 `state.AdvanceTo(step.AdvancedToMs)`（即评审 B6 的旧行为），
        // 这条测试**仍然绿**——因为两条路径在这条轨迹上的**收益读数完全相同**
        // （`reward=1240` 两边一致），只是 `ValueEquals=False`（差异在复唱组/量谱的
        // 内部记账上，而它今天不影响 Score）。
        //
        // 所以这条测试钉的是"**残差可读出且很小**"这个可观测结果，**不是**"走的是内核接口"
        // 这个机制。后者只有代码结构能保证（`ReplayResidual` 里那一行）
        // ——不假装它被测试覆盖了。
    }
    /// <summary>
    /// **教师能看到带目标的动作**——评审 P3 的"半域从未被触及"的回归网。
    ///
    /// <para>
    /// `CreateStart` 不建敌人 ⇒ `EnemyCount = 0` ⇒ 需要目标的那半域
    /// （两条 DoT、辉煌箭、九天连箭……）在真实证据里**一次都不会出现**。
    /// 实测：30 秒轨迹 12 步、**0 个带目标动作**，而"完整可行轨迹"这个词撑不住。
    /// </para>
    /// <para>
    /// 这一条钉的是**域**而不是**轨迹**：加了敌人之后候选域里必须出现带目标的动作。
    /// 我实测过"加了敌人之后轨迹里仍然 0 个带目标动作"——因为 `Small` 上限（6 动作）下
    /// oracle 选了自我动作。那是预算与收益的取舍，**不是缺陷**；
    /// 拿"轨迹里有带目标动作"当判据会是一条随预算飘的假判据。
    /// </para>
    /// </summary>
    [Fact]
    public void TheTeacherCanSeeTargetedActionsOnceATargetExists()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(30_000);

        // ① 没有敌人：域里没有带目标的动作（这是"半域消失"的成因）。
        var bare = kernel.CreateStart();
        Assert.Equal(0, bare.EnemyCount);
        Assert.Equal(0, HostileCandidateCount(kernel, bare));

        // ② 加一个可攻击的敌人：域里必须出现带目标的动作。
        var withTarget = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref withTarget, PlanTargetId.For(7UL, 1));
        Assert.Equal(1, withTarget.EnemyCount);
        Assert.True(
            HostileCandidateCount(kernel, withTarget) > 0,
            "with an actionable enemy the domain must contain targeted actions");
    }

    private static int HostileCandidateCount(IPlanningKernel kernel, in PlannerState state)
    {
        Span<PlanAction> domain = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, domain, out _);
        var hostile = 0;
        for (var index = 0; index < count; index++)
        {
            if (!domain[index].Target.Enemy.IsNone)
                hostile++;
        }

        return hostile;
    }
    /// <summary>
    /// **`LabelAll` 的每个状态用相对自己的视界**（接进 CLI 时暴露的缺陷）。
    ///
    /// <para>
    /// 与 `PlanReconciler.Run` 同一条：`PlanOracle.Solve` 的 `horizonMs` 是**绝对时刻**
    /// 且校验 `>= start.NowMs`，而一批状态各自的 `NowMs` 不同（采样器实测 600…16700）。
    /// 传同一个值会让"晚状态 + 短视界"直接抛 `ArgumentOutOfRangeException`。
    /// </para>
    /// <para>
    /// **这条缺陷是接进 CLI 之后才暴露的**——它在此之前只在测试里被调用，
    /// 而测试用的都是 `NowMs = 0` 的起点。这正是"类型进生产路径"的价值：
    /// 一个只在测试里被调用的类型，它的边界条件从来没被真实输入碰过。
    /// </para>
    /// </summary>
    [Fact]
    public void LabelAllUsesEachStatesOwnHorizon()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref seed, PlanTargetId.For(7UL, 1));

        var samples = new PlannerState[8];
        var count = new PlanStateSampler(kernel, seed: 7).Sample(seed, 60_000, 8, 6, samples);
        Assert.True(count > 1);

        // 前置：这些起点的时刻真的不同（否则这条测试验的不是"异时刻"）。
        var latest = 0L;
        foreach (var state in samples.AsSpan(0, count))
            latest = Math.Max(latest, state.NowMs);
        Assert.True(latest > 0, "the sampled starts must not all be at t=0");

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var labels = new PlanTeacherLabel[count];

        // 修前这里会抛 ArgumentOutOfRangeException（视界 600 < 某个起点的 NowMs）。
        var produced = PlanTeacher.LabelAll(kernel, samples.AsSpan(0, count), 600,
            PlanOracleLimits.Small, buffer, labels);

        Assert.Equal(count, produced);
        for (var index = 0; index < produced; index++)
            Assert.Equal(samples[index].NowMs, labels[index].AtMs);
    }

    /// <summary>
    /// **null-test 真的能跑出残差**（不是 `NaN`）。
    ///
    /// <para>
    /// 接进 CLI 时发现的第二个缺陷：`ReplayResidual` 没有把 `CombatEndMs` 对齐到本次视界，
    /// 于是重放结束时 `NowMs` 还在视界内、`TerminalValue` 返回 `NaN`
    /// ⇒ **每一次重放都返回 `NaN`**（实测 8/8 全 NaN），null-test 一次都没真跑过。
    /// </para>
    /// <para>
    /// 这是同一个缺陷族的**第三次**出现：`Label`、`Solve`、`ReplayResidual` 三个入口
    /// 各算一次视界，而只有前两个做了对齐。
    /// </para>
    /// </summary>
    [Fact]
    public void TheReplayResidualIsReadableNotAlwaysNaN()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var label = PlanTeacher.Label(
            kernel, kernel.CreateStart(), 600, PlanOracleLimits.Small,
            new PlanAction[PlanCapacity.CandidateActions]);

        Assert.True(label.CanBeReplayed);
        var residual = PlanTeacher.ReplayResidual(
            kernel, kernel.CreateStart(), label.Trajectory, label, 600);

        Assert.False(float.IsNaN(residual), "the null-test must produce a residual, not NaN");
        Assert.InRange(residual, -0.01f, 0.01f);
    }
    /// <summary>
    /// **`PlanSample` 有生产者了**（契约"完整教师元数据"的可编译载体）。
    ///
    /// <para>
    /// `PlanSample` 的注释从 P0 起就写着"类型在 P0 冻结，**填写要等 P3 的教师**"。
    /// 在此之前它在 `src/`+`tools/` 里**零生产者**——契约要求的那份清单
    /// （状态/候选/`ReturnToGo`/`TerminalValue`/可行性/预算/视界/随机场景/证据等级）
    /// 只是一份类型，没有任何东西往里填。
    /// </para>
    /// <para>
    /// 判据三句：① 可用标签产出的样本 `IsFeasible` 为真；② **证据等级跟随可信度**
    /// （`Proven` ⇒ `Oracle`，`BudgetLimited` ⇒ `HighBudgetTeacher`），
    /// 不是调用方随口给；③ 两个标签量**分开填**——混成一个数会让标签算术不再成立。
    /// </para>
    /// </summary>
    [Fact]
    public void TheTeacherProducesContractSamples()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 600;
        var label = PlanTeacher.Label(kernel, start, horizon, PlanOracleLimits.Small, buffer);
        Assert.True(label.IsUsable);

        var sample = PlanTeacher.ToSample(
            kernel, start, label, horizon, PlanOracleLimits.Small.NodeBudget);

        Assert.True(sample.IsFeasible);
        Assert.Equal(label.ReturnToGo, sample.ReturnToGo);
        Assert.Equal(horizon, sample.HorizonMs);
        Assert.Equal(PlanOracleLimits.Small.NodeBudget, sample.TeacherNodeBudget);

        // 证据等级跟随可信度，不是随口给的。
        var expected = label.Confidence switch
        {
            PlanTeacherConfidence.Proven => PlanEvidenceLevel.Oracle,
            PlanTeacherConfidence.BudgetLimited => PlanEvidenceLevel.HighBudgetTeacher,
            _ => PlanEvidenceLevel.Heuristic
        };
        Assert.Equal(expected, sample.EvidenceLevel);
    }
    /// <summary>
    /// **真实诗人内核上义务必须承重**（P3 第四次评审 N1 —— 本轮最严重的缺陷）。
    ///
    /// <para>
    /// 修前实测：起点带 `ActionObligation#100@[2000,8000)`、视界 10 000，
    /// oracle 报 `Feasible score=1516`，而方案里**一次都没打 100**，末端已 `Missed`。
    /// 把 subject 换成域里不存在的 `999_999`，结果**逐字节相同**。
    /// 违反 `planner-acceptance-v1.md` 必过门"义务无解不得静默成功"。
    /// </para>
    /// <para>
    /// <b>为什么 406 条测试全绿却漏了它</b>：它们跑的是 `ToyKernel`，而 `ToyKernel`
    /// 在 `CandidateActions` 里有一条"义务已错过 ⇒ 返回 0"的判据，**真实内核没有**。
    /// 测试替身比被测实现更严格——这是最难发现的一类缺口。
    /// </para>
    /// <para>
    /// 判据两侧，缺一不可：① 可满足的义务必须**真的被满足**（方案里出现该动作）；
    /// ② 不可满足的义务**不得**报 `Feasible`。只验 ② 会被"一律报不可行"骗过。
    /// </para>
    /// </summary>
    [Fact]
    public void ObligationsActuallyBindOnTheRealKernel()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref seed, PlanTargetId.For(7UL, 1));
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // ① 可满足：方案里必须真的出现该动作。
        var satisfiable = seed;
        // **点名的动作必须在 100 级真实存在。**
        //
        // 上一版点的是 100（venomous-bite）：它在 64 级之后已被 7406（caustic-bite）取代，
        // 于是候选域里根本没有它，义务永远无法满足，搜索只能报
        // `BudgetExhaustedWithoutFeasible`——这不是"义务绑不住"，是夹具点了一个不存在的动作。
        Assert.True(satisfiable.TryAddObligation(
            PlanConstraintKind.ActionObligation, 7_406,
            seed.NowMs + 2_000, seed.NowMs + 8_000, PlanFactStamp.Observed));

        var satisfied = PlanOracle.Solve(kernel, satisfiable, satisfiable.NowMs + 10_000, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanResultStatus.Feasible, satisfied.Status);

        var played = 0;
        foreach (var step in satisfied.Steps.ToArray())
        {
            if (!step.IsAdvance && step.Action.ActionId == 7_406)
                played++;
        }

        Assert.True(played > 0, "a satisfiable obligation must actually be satisfied by the plan");

        // ② 不可满足：不得报 Feasible。
        var impossible = seed;
        Assert.True(impossible.TryAddObligation(
            PlanConstraintKind.ActionObligation, 999_999,
            seed.NowMs + 2_000, seed.NowMs + 8_000, PlanFactStamp.Observed));

        var unsatisfied = PlanOracle.Solve(kernel, impossible, impossible.NowMs + 10_000, PlanOracleLimits.Small, buffer);
        Assert.NotEqual(PlanResultStatus.Feasible, unsatisfied.Status);
    }
    /// <summary>
    /// **样本必须带真实的候选域与随机场景声明**（P3 第四次评审 N4/N5）。
    ///
    /// <para>
    /// 修前：`ToSample` 恒传 `Candidates = Empty`、`StochasticScenario = None`，
    /// 而 `PlanSample.Validate` 只查"两个数组长度相等"，于是 `0 == 0` **静默通过**。
    /// 契约 `planner-v1.md` 要求样本记录"候选动作/目标/时间"，三个维度结构性为空
    /// 而 `samples=8` 看起来像齐了——"读数看起来合理"的最坏形态。
    /// </para>
    /// <para>
    /// 判据三句：① 候选非空且与时刻一一对应；② `Validate()` 通过（形状自洽）；
    /// ③ 随机场景**已声明**（`IsDeclared`）——"未声明"与"确实无随机"是两件事。
    /// </para>
    /// </summary>
    [Fact]
    public void SamplesCarryARealCandidateDomainAndScenario()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 600;
        var label = PlanTeacher.Label(kernel, start, horizon, PlanOracleLimits.Small, buffer);
        Assert.True(label.IsUsable);

        var sample = PlanTeacher.ToSample(
            kernel, start, label, horizon, PlanOracleLimits.Small.NodeBudget);

        // ① 候选真的填了，且时刻一一对应。
        Assert.False(sample.Candidates.IsEmpty, "a sample must record the candidate domain");
        Assert.Equal(sample.Candidates.Length, sample.CandidateAtMs.Length);

        // ② 形状自洽。
        Assert.Null(sample.Validate());

        // ③ 随机场景已声明（不是 `None` 的"未声明"）。
        Assert.True(
            sample.StochasticScenario.IsDeclared,
            "a sample must declare its scenario; 'undeclared' is not the same as 'deterministic'");
    }

    /// <summary>
    /// **`PlanSample.Validate` 拒绝空候选集**——反例护栏。
    ///
    /// <para>
    /// 这条单独存在，因为上面那条验的是"生产者填了"。若 `Validate` 仍然接受空集，
    /// 那么将来任何一条忘记填候选的路径都会静默通过——而 `0 == 0` 正是它原来的漏洞。
    /// </para>
    /// </summary>
    [Fact]
    public void AnEmptyCandidateDomainIsRejectedByValidate()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var start = kernel.CreateStart();

        var empty = new PlanSample(
            start,
            candidates: ReadOnlyMemory<PlanAction>.Empty,
            candidateAtMs: ReadOnlyMemory<long>.Empty,
            returnToGo: 100f,
            terminalValue: 0f,
            isFeasible: true,
            teacherNodeBudget: 500_000,
            horizonMs: start.NowMs + 600,
            stochasticScenario: new PlanStochasticScenario(0L, "deterministic-world"),
            evidenceLevel: PlanEvidenceLevel.HighBudgetTeacher);

        var problem = empty.Validate();
        Assert.NotNull(problem);
        Assert.Contains("candidate", problem, StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>
    /// **"完整回报"的判据是来源（终止档），不是尾项数值。**
    ///
    /// <para>
    /// 旧判据是 <c>|视界分| + |末端估值| &gt; 0</c>，理由写的是"从数值识别来源"。
    /// 它把唯一正确的答案判成了错的：**走到真实终局时，终局之后没有未来，
    /// 那两项本来就该是 0**。计划 §2.4 的裁决原话是"从被标注状态开始、完整执行到
    /// 真实终局的未来累计奖励，就是有效的 Monte Carlo return；真终局 <c>V=0</c> 正确"，
    /// 非法的是"短搜索窗口冒充终点 / 混入 root 之前历史 / 无来源补尾值"。
    /// </para>
    /// <para>
    /// 判据四侧，少任何一侧都能被一个偷懒实现骗过：
    /// </para>
    /// <list type="number">
    /// <item><description>真终局 + 正回报 ⇒ <c>true</c>（否则"永远 false"就过关了）；</description></item>
    /// <item><description>真终局 + **零**回报 ⇒ <c>true</c>——合法零回报不因数值是零而失去来源；</description></item>
    /// <item><description>截断（窗口到期）⇒ <c>false</c>，哪怕数值是正的；</description></item>
    /// <item><description>读不出（<c>NaN</c>）⇒ <c>false</c>。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void ACompleteReturnIsRecognisedByItsTerminationNotByANonZeroTail()
    {
        // ①② 真终局：正回报与零回报都必须算数。
        Assert.True(PlanTeacherLabel.ComputeIsValueEstimate(100f, PlanEpisodeTermination.CombatEnded));
        Assert.True(
            PlanTeacherLabel.ComputeIsValueEstimate(0f, PlanEpisodeTermination.CombatEnded),
            "a legitimate zero return to a real terminal must not lose its provenance just because it is zero");
        Assert.True(PlanTeacherLabel.ComputeIsValueEstimate(0f, PlanEpisodeTermination.Died));

        // ③ 截断不是终局：窗口到期、预算用完、步数封顶、信息缺失，四档都要判否。
        Assert.False(PlanTeacherLabel.ComputeIsValueEstimate(100f, PlanEpisodeTermination.HorizonReached));
        Assert.False(PlanTeacherLabel.ComputeIsValueEstimate(100f, PlanEpisodeTermination.BudgetReached));
        Assert.False(PlanTeacherLabel.ComputeIsValueEstimate(100f, PlanEpisodeTermination.CapReached));
        Assert.False(PlanTeacherLabel.ComputeIsValueEstimate(100f, PlanEpisodeTermination.InformationGap));
        Assert.False(PlanTeacherLabel.ComputeIsValueEstimate(100f, PlanEpisodeTermination.Unknown));

        // ④ 读不出就是读不出。
        Assert.False(PlanTeacherLabel.ComputeIsValueEstimate(float.NaN, PlanEpisodeTermination.CombatEnded));
    }

    /// <summary>
    /// **端到端：走完整场战斗的标签是完整回报，尾项为零，且数值等于累计奖励。**
    ///
    /// <para>
    /// 这是验收 5 的行为面。旧实现下这一支会被判成"不是价值估计"——不是因为它错了，
    /// 而是因为它的尾项恰好是 0。反过来，一个只滚到窗口末尾的标签必须判否，
    /// **哪怕它的数值是正的**。
    /// </para>
    /// <para>
    /// 夹具是玩具内核：<c>CreateStart</c> 把 <c>CombatEndMs</c> 钉在内核构造视界上，
    /// 所以"标注视界 = 内核视界"就是"走到真实终局"，而"标注视界 &lt; 内核视界"
    /// 就是"只看了战斗的一段"。
    /// </para>
    /// </summary>
    [Fact]
    public void ALabelThatReachesTheCombatEndIsACompleteReturnWithAZeroTail()
    {
        const int horizonMs = 5_000;
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 视界正好覆盖战斗终点 ⇒ 走完整场战斗。
        var whole = PlanTeacher.Label(kernel, start, start.NowMs + horizonMs, PlanOracleLimits.Small, buffer);
        Assert.True(whole.IsUsable, "the fixture must label the whole combat");
        Assert.Equal(PlanEpisodeTermination.CombatEnded, whole.Termination);
        Assert.True(
            whole.IsValueEstimate,
            "a label that reached the real combat end is a complete return; its zero tail does not disprove that");

        // **不得伪造非零尾项**：走到终局时末端两项必须是 0，所以回报 == 累计奖励。
        var replayed = PlanTeacher.ReplayResidual(
            kernel, start, whole.Trajectory, whole, start.NowMs + horizonMs);
        Assert.False(float.IsNaN(replayed), "the label must be replayable");
        Assert.Equal(whole.ReturnToGo, whole.ReturnToGo - replayed, 3);

        // 只滚到战斗的一段 ⇒ 截断，不许冒充完整回报，哪怕数值是正的。
        var partial = PlanTeacher.Label(
            kernel, start, start.NowMs + 2_500, PlanOracleLimits.Small, buffer);
        Assert.True(partial.IsUsable, "the fixture must also label a truncated window");
        Assert.Equal(PlanEpisodeTermination.HorizonReached, partial.Termination);
        Assert.True(partial.ReturnToGo > 0f, "the fixture must give the truncated window a positive return");
        Assert.False(
            partial.IsValueEstimate,
            "a window that stops short of the combat end is not a complete return, however positive its number");
    }
    /// <summary>
    /// **推进边必须记录跨过区间的被动收益**（P3 第五次评审 B1，blocker）。
    ///
    /// <para>
    /// 修前：`PlanOracle` 的推进边把 `accumulatedReward` 原样传下去，注释写"代价由期界与
    /// 累计收益自然体现"——**那句话是假的**。在这个内核上，时间过去本身产生收益：
    /// DoT 跳伤、团队支援窗、复唱恢复。丢弃它们让 oracle **系统性低估**（评审实测 35.6%）。
    /// </para>
    /// <para>
    /// 更严重的后果：`ReplayResidual` 用同一个漏记算式重放 ⇒ `meanResidual=0` 是
    /// **两个错数互相印证**——看起来像"标签自洽"，实际是"两边都少算了同一笔"。
    /// </para>
    /// <para>
    /// 判据：**挂上 DoT 之后**（这样推进才真的有收益），oracle 报的 `CumulativeReward`
    /// 必须与独立重放（逐区间计费）**逐位相同**。不挂 DoT 时两边都是 0，
    /// 测试会变成空转。
    /// </para>
    /// </summary>
    [Fact]
    public void TheOracleCountsPassiveRewardAcrossAdvanceEdges()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 先挂一条 DoT，让"纯推进"真的产生跳伤。
        var seeded = start;
        var count = kernel.CandidateActions(seeded, buffer, out _);
        var dotApplied = false;
        for (var index = 0; index < count; index++)
        {
            if (buffer[index].ActionId != 7_406 || buffer[index].Target.Enemy.IsNone)
                continue;

            kernel.Apply(seeded, buffer[index], out var afterDot, out _);
            seeded = afterDot;
            dotApplied = true;
            break;
        }

        Assert.True(dotApplied, "the fixture needs a DoT on the target");

        // 前置：纯推进确实有收益（否则这条测试验不到漏记）。
        var probe = seeded;
        var advancedProbe = probe;
        advancedProbe.AdvanceTo(probe.NowMs + 3_000);
        Assert.True(
            kernel.RewardOfTransition(probe, default, advancedProbe, probe.NowMs, probe.NowMs + 3_000) > 0f,
            "advancing time with a DoT must produce passive reward");

        var result = PlanOracle.Solve(kernel, seeded, seeded.NowMs + 20_000, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanResultStatus.Feasible, result.Status);

        // 独立重放：逐区间计费。
        var state = seeded;
        var truth = 0f;
        foreach (var step in result.Steps.ToArray())
        {
            if (step.IsAdvance)
            {
                var from = state.NowMs;
                var advanced = state;
                advanced.AdvanceTo(step.AdvancedToMs);
                truth += kernel.RewardOfTransition(state, default, advanced, from, step.AdvancedToMs);
                state = advanced;
                continue;
            }

            Assert.True(kernel.Apply(state, step.Action, out var next, out var effectiveAtMs));
            truth += kernel.RewardOfTransition(state, step.Action, next, state.NowMs, effectiveAtMs);
            state = next;
        }

        Assert.Equal(truth, result.Reward.CumulativeReward, 2);
    }
    /// <summary>
    /// **样本的 `TerminalValue` 不得被"钉成"结构性的 0**（P3 第五次评审 B2，blocker）。
    ///
    /// <para>
    /// 修前 `ToSample` 的 `ReplayTerminalValue` 里写 `state.CombatEndMs = horizonMs`，
    /// 于是末端必然"越过终点" ⇒ `TerminalValue` 恒走 `0` 那条分支。
    /// 六格 48 个 feasible 样本的 `tv` **全是 0**，而 `Validate()` 只查 `NaN` 不查 0，
    /// 所以一路绿灯——一个结构性的 0 被当成"确实没有未来"。
    /// </para>
    /// <para>
    /// 契约（`planner-v1.md`）说 `TerminalValue` 是"从末端到**战斗终点**的期望收益"。
    /// 当终点远在视界之后时，内核的既定立场就是返回 `NaN`（精确 V 要解整个 MDP）。
    /// 把 `CombatEndMs` 钉在视界上强行让它算出 0，**正是 §10.3 点名禁止的"短视界加零终值"**。
    /// </para>
    /// <para>
    /// 判据两侧：① 真实域上样本的 `tv` **不得是那个被钉出来的 0**——读不出就该是 `NaN`；
    /// ② `ReturnToGo` 仍然可读（放宽判据不等于两个都不查）。
    /// </para>
    /// </summary>
    [Fact]
    public void SampleTerminalValueIsNotPinnedToZero()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var step = PlanCurriculum.Step(PlanCurriculumStage.FullCycle);
        var limits = PlanCurriculum.LimitsFor(step, PlanOracleLimits.Small);
        var horizonMs = start.NowMs + step.HorizonMs;

        var label = PlanTeacher.Label(kernel, start, horizonMs, limits, buffer);
        Assert.True(label.IsUsable);

        var sample = PlanTeacher.ToSample(kernel, start, label, horizonMs, limits.NodeBudget);

        // ① `TerminalValue` 不能是那个"钉出来的 0"。战斗终点远在视界之后 ⇒ 如实未知。
        Assert.True(
            float.IsNaN(sample.TerminalValue),
            $"a terminal value the kernel cannot read must be NaN, not a pinned {sample.TerminalValue}");

        // ② 但 `ReturnToGo` 仍必须可读。
        Assert.False(float.IsNaN(sample.ReturnToGo));
        Assert.Equal(label.ReturnToGo, sample.ReturnToGo);

        // ③ 读数未知时 `HasLabels` 必须为假——下游不会把 NaN 当 0 用。
        Assert.False(sample.HasLabels);
    }

    /// <summary>
    /// **`LabelAllScenarios` 的三个出口必须彼此可分辨**：空种子退回求积、单种子退化成一条世界线、
    /// 多种子才是均值 + 方差。
    ///
    /// <para>
    /// 为什么这条值得单独立一条：这三条路给出的 `ReturnToGo` 都是"一个可用的浮点数"，
    /// 读数上完全同形。若"没开场景"与"开了 N=0"给出两套不同的训练数据，
    /// 那这件事只会表现为"重训出来的模型略有不同"，而不会表现为一条失败。
    /// </para>
    /// <para>
    /// 视界按每个状态自己算这条也在这里再钉一次：起点沿用 <see cref="LabelAllUsesEachStatesOwnHorizon"/>
    /// 的采样方式，晚起点 + 短视界会直接抛 `ArgumentOutOfRangeException`。
    /// </para>
    /// </summary>
    [Fact]
    public void LabelAllScenariosDistinguishesNoScenariosOneScenarioAndMany()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref seed, PlanTargetId.For(7UL, 1));

        var samples = new PlannerState[4];
        var count = new PlanStateSampler(kernel, seed: 7).Sample(seed, 60_000, 4, 2, samples);
        Assert.True(count > 1);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var limits = PlanCurriculum.LimitsFor(
            PlanCurriculum.Step(PlanCurriculumStage.BasicMechanics), PlanOracleLimits.Small);

        var quadrature = new PlanTeacherLabel[count];
        var empty = new PlanTeacherLabel[count];
        var single = new PlanTeacherLabel[count];
        var many = new PlanTeacherLabel[count];

        var produced = PlanTeacher.LabelAllScenarios(
            kernel, samples.AsSpan(0, count), 1_800, limits, buffer, quadrature, []);
        Assert.Equal(count, produced);

        // 零个种子与"不传种子"必须是同一件事，逐位相同。
        produced = PlanTeacher.LabelAll(
            kernel, samples.AsSpan(0, count), 1_800, limits, buffer, empty);
        Assert.Equal(count, produced);
        for (var index = 0; index < count; index++)
        {
            Assert.Equal(empty[index].ReturnToGo, quadrature[index].ReturnToGo);
            Assert.Equal(empty[index].RolloutCount, quadrature[index].RolloutCount);
            Assert.True(float.IsNaN(quadrature[index].ReturnToGoVariance));
        }

        // 一条世界线：rollout 数为 1，方差按定义 NaN（不是 0）。
        ulong[] one = [3UL];
        produced = PlanTeacher.LabelAllScenarios(
            kernel, samples.AsSpan(0, count), 1_800, limits, buffer, single, one);
        Assert.Equal(count, produced);
        for (var index = 0; index < count; index++)
        {
            if (!single[index].IsUsable)
                continue;

            Assert.Equal(1, single[index].RolloutCount);
            Assert.True(float.IsNaN(single[index].ReturnToGoVariance), "one rollout has no variance; NaN is not 0");
        }

        // 多条世界线：至少有一条给出了可读方差，且 rollout 数与种子数一致。
        ulong[] manySeeds = [3UL, 5UL, 8UL, 13UL];
        produced = PlanTeacher.LabelAllScenarios(
            kernel, samples.AsSpan(0, count), 1_800, limits, buffer, many, manySeeds);
        Assert.Equal(count, produced);
        var varianceReadable = 0;
        for (var index = 0; index < count; index++)
        {
            if (!many[index].IsUsable)
                continue;

            Assert.Equal(manySeeds.Length, many[index].RolloutCount);
            if (!float.IsNaN(many[index].ReturnToGoVariance))
                varianceReadable++;
        }

        Assert.True(varianceReadable > 0, "enumerating four world lines must make the variance readable somewhere");
    }
}
