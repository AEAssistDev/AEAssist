using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **R4.1：截断不得冒充终局**（`docs/plans/2026-10-30-bard-top20-refactor-review.md` §7.1 第 3 条）。
///
/// <para>
/// 计划的原话是"真实战斗结束为 terminal；预算截止是 truncated，**不给零尾回报**"。
/// 这一组测试钉的是那两句话在类型上可分辨，而不是靠注释声明。
/// </para>
/// <para>
/// <b>为什么这组测试必须存在。</b>本仓已经在这个形状上错过一次：`PlanTeacher.ReplayTerminalValue`
/// 曾把 `CombatEndMs` 钉在视界上，于是 48 个样本的 `tv` 全是 0，而 `Validate()` 只查
/// `NaN` 不查 0，一路绿灯。那个错误的形状是"**搜索很干净地穷尽了一个提前钉死的窗口**"——
/// `OptimalityProven` 为真、`CapReached` 为假、所有既有读数都正常，
/// 唯一能说明问题的事实是"这个窗口早于战斗终点"。在本轮之前，那个事实**没有任何字段承载**。
/// </para>
/// </summary>
public sealed class PlanTeacherTerminationTests
{
    /// <summary>
    /// **战斗终点未知 ⇒ 不管搜得多干净，都不是终局。**
    ///
    /// <para>
    /// 这是"教师不读未来"最细的一条分支（§4.3"高预算不等于多看未来"）：
    /// <c>CombatEndMs</c> 未知意味着**没有任何人知道这场战斗还有多久**。
    /// 一次穷尽的搜索在那种状态下只能证明"这 600ms 内最优"，
    /// 而它的末端那笔 0 是"我没往下看"，不是"后面没有了"。
    /// </para>
    /// <para>
    /// 把未知读成"打到视界就是打完了"，正是教师替学生**编造未来**的形状。
    /// 它不会在数值上留下痕迹（`Score` 照样自洽），只会在这一档上留下痕迹。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnknownCombatEndIsNeverATerminalEvenWhenTheSearchIsClean()
    {
        var kernel = new BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        // 把战斗终点抹成"不知道"：没有人知道后面还有多久。
        start.CombatEndMs = PlannerClock.UnknownMs;

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 600;
        var label = PlanTeacher.Label(kernel, start, horizon, PlanOracleLimits.Small, buffer);

        Assert.True(label.IsUsable);
        Assert.False(
            label.Termination.IsTerminal(),
            $"an unknown combat end must not read as terminal: {label.Termination.Describe()}");
        Assert.Equal(PlanEpisodeTermination.HorizonReached, label.Termination);
    }

    /// <summary>
    /// **窗口早于战斗终点 ⇒ 截断，不是终局。**
    ///
    /// <para>
    /// 这是本轮的核心判据。真实诗人内核的 `CreateStart()` 把 `CombatEndMs` 设成构造期视界
    /// （60 000），而标注只跑 600ms —— 一次搜索在 600ms 处穷尽，它**没有**证明
    /// "战斗在那时结束"。
    /// </para>
    /// <para>
    /// 反向判据（下面那条）必须同时存在：否则"一律报截断"也能过这一条。
    /// </para>
    /// </summary>
    [Fact]
    public void AWindowEndingBeforeTheCombatIsATruncationNotATerminal()
    {
        var kernel = new BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        Assert.True(PlannerClock.IsKnown(start.CombatEndMs));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 600;
        var label = PlanTeacher.Label(kernel, start, horizon, PlanOracleLimits.Small, buffer);

        Assert.True(label.IsUsable);
        // 窗口 600ms 远早于战斗终点 60 000ms：这是截断。
        Assert.Equal(PlanEpisodeTermination.HorizonReached, label.Termination);
        Assert.True(label.Termination.IsTruncated());
        Assert.False(label.Termination.IsTerminal());
        // 它**不能**被当成终局样本训练。
        Assert.False(label.IsTerminalSample, "a label whose window ends before the fight must not read as terminal");
    }

    /// <summary>
    /// **反方向：视界盖住战斗终点 ⇒ 真终局。**
    ///
    /// <para>
    /// 与上一条成对：只验"早于就报截断"的话，一个"永远返回截断"的实现也能全绿。
    /// 这条要求判据**两侧都动**。
    /// </para>
    /// </summary>
    [Fact]
    public void AWindowCoveringTheCombatEndIsATerminal()
    {
        var kernel = new BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        var horizon = start.NowMs + 600;

        // 把战斗终点搬进窗口内：现在"走到视界"就是"走到战斗结束"。
        start.CombatEndMs = horizon;

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var label = PlanTeacher.Label(kernel, start, horizon, PlanOracleLimits.Small, buffer);

        Assert.True(label.IsUsable);
        Assert.Equal(PlanEpisodeTermination.CombatEnded, label.Termination);
        Assert.True(label.Termination.IsTerminal());
        Assert.True(label.IsTerminalSample);
    }

    /// <summary>
    /// **死亡是终局，而且优先于"战斗还在打"。**
    ///
    /// <para>
    /// 死亡截短了未来：把它读成"窗口结束"会让这条世界线的均值偏高，
    /// 而它恰恰是"这个状态其实很糟"的最强信号。
    /// </para>
    /// </summary>
    [Fact]
    public void ADiedStartIsATerminalEvenWhenTheWindowEndsEarly()
    {
        var kernel = new BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        start.IsDead = true;

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        // 窗口依然早于战斗终点——死亡必须压过它。
        var label = PlanTeacher.Label(kernel, start, start.NowMs + 600, PlanOracleLimits.Small, buffer);

        Assert.Equal(PlanEpisodeTermination.Died, label.Termination);
        Assert.True(label.Termination.IsTerminal());
    }

    /// <summary>
    /// **一次连解都没找到的标注，也要带上"为什么没找到"。**
    ///
    /// <para>
    /// 一个笼统的 `Unusable` 让"预算不够"与"这个局面真的无解"在读数上同形，
    /// 而它们的处置相反（加预算 / 换策略）。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnusableLabelStillExplainsWhyThereIsNoAnswer()
    {
        var kernel = new BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        // 1 个动作的上限配上一个需要多发的义务窗口：一定撞上限。
        var tight = PlanOracleLimits.SingleAction;
        start.TryAddObligation(
            PlanConstraintKind.ActionObligation, 100,
            start.NowMs + 2_000, start.NowMs + 8_000, PlanFactStamp.Observed);

        var label = PlanTeacher.Label(kernel, start, start.NowMs + 10_000, tight, buffer);

        // 要么没找到解（则必须说是预算），要么找到了（则必须有终止档）。
        // 无论哪一边，"Unknown 且 Unusable" 这个组合都不该出现——
        // 那正是"什么都没说清"的形状。
        Assert.True(
            label.Termination.IsKnown(),
            $"an unusable label must say why: termination={label.Termination.Describe()} usable={label.IsUsable}");
    }

    /// <summary>
    /// **单次续跑的方差估不出，是 `NaN` 而不是 0。**
    ///
    /// <para>
    /// 0 是"每次都一模一样"——一个强得多的断言。把它当默认值会让所有单次标签
    /// 都声称自己零方差，于是"只跑了一次"与"跑了八次、每次相同"在读数上同形。
    /// </para>
    /// </summary>
    [Fact]
    public void ASingleRolloutHasNoVarianceRatherThanZero()
    {
        var kernel = new BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var label = PlanTeacher.Label(kernel, start, start.NowMs + 600, PlanOracleLimits.Small, buffer);

        Assert.True(label.IsUsable);
        Assert.Equal(1, label.RolloutCount);
        Assert.True(float.IsNaN(label.ReturnToGoVariance), "a single rollout cannot estimate variance");
    }

    /// <summary>
    /// **多次续跑合成：均值、样本方差、次数、最弱可信度。**
    ///
    /// <para>
    /// 判据逐项手算（数值故意选成能被心算核对的）：三次 100 / 200 / 300，
    /// 均值 200、样本方差 ((100−200)²+(200−200)²+(300−200)²)/2 = 10 000。
    /// </para>
    /// <para>
    /// 除以 n−1 而不是 n：这些 rollout 是同一状态上的抽样，估的是那个分布的方差；
    /// 除以 n 会系统性低估（此例会给 6 666.67，差 33%）。
    /// </para>
    /// </summary>
    [Fact]
    public void AggregatingRolloutsGivesTheMeanAndTheSampleVariance()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();

        var rollouts = new[]
        {
            MakeLabel(state, returnToGo: 100f, PlanTeacherConfidence.Proven, PlanEpisodeTermination.HorizonReached),
            MakeLabel(state, returnToGo: 200f, PlanTeacherConfidence.Proven, PlanEpisodeTermination.HorizonReached),
            MakeLabel(state, returnToGo: 300f, PlanTeacherConfidence.Proven, PlanEpisodeTermination.HorizonReached)
        };

        var aggregate = PlanTeacher.Aggregate(rollouts, state);

        Assert.True(aggregate.IsUsable);
        Assert.Equal(200f, aggregate.ReturnToGo, 3);
        Assert.Equal(10_000f, aggregate.ReturnToGoVariance, 1);
        Assert.Equal(3, aggregate.RolloutCount);
        // 三次都是截断 ⇒ 合并后仍是截断，且**不**是终局样本。
        Assert.Equal(PlanEpisodeTermination.HorizonReached, aggregate.Termination);
        Assert.False(aggregate.IsTerminalSample);
    }

    /// <summary>
    /// **均值只在每一次都自证最优时才能自称 `Proven`。**
    ///
    /// <para>
    /// 把八次里七次 `Proven` 加一次 `BudgetLimited` 的平均值标成"已证明最优"，
    /// 就是用多数票给少数派的截断盖章——而截断恰恰是"这条 rollout 没搜完"的凭据。
    /// </para>
    /// </summary>
    [Fact]
    public void AnAggregateTakesTheWeakestConfidenceAmongItsRollouts()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();

        var rollouts = new[]
        {
            MakeLabel(state, returnToGo: 100f, PlanTeacherConfidence.Proven, PlanEpisodeTermination.CombatEnded),
            MakeLabel(state, returnToGo: 200f, PlanTeacherConfidence.Proven, PlanEpisodeTermination.CombatEnded),
            // 一次预算受限就足以降级整份均值。
            MakeLabel(state, returnToGo: 300f, PlanTeacherConfidence.BudgetLimited, PlanEpisodeTermination.CombatEnded)
        };

        var aggregate = PlanTeacher.Aggregate(rollouts, state);

        Assert.Equal(PlanTeacherConfidence.BudgetLimited, aggregate.Confidence);
        Assert.Equal(200f, aggregate.ReturnToGo, 3);
    }

    /// <summary>
    /// **合并终止档：截断胜过终局，"不知道"胜过一切。**
    ///
    /// <para>
    /// 三条规则各自有反例价值：
    /// ① 一次截断就够让整份均值不可当终局用（否则"多数是真的"会把少数派的截断洗掉）；
    /// ② `Unknown` 不能被平均掉——一条来路不明的标签混进均值，
    /// 那个均值就不知道自己在估什么；
    /// ③ 死亡压过"战斗打完了"（死亡截短了未来，读成打完会让均值偏高）。
    /// </para>
    /// </summary>
    [Fact]
    public void CombiningTerminationsKeepsTheLeastTrustworthyOne()
    {
        // ① 截断胜过终局。
        Assert.Equal(
            PlanEpisodeTermination.HorizonReached,
            PlanEpisodeTermination.CombatEnded.Combine(PlanEpisodeTermination.HorizonReached));
        Assert.Equal(
            PlanEpisodeTermination.BudgetReached,
            PlanEpisodeTermination.BudgetReached.Combine(PlanEpisodeTermination.Died));

        // ② 不知道胜过一切（两个方向都查）。
        Assert.Equal(
            PlanEpisodeTermination.Unknown,
            PlanEpisodeTermination.Unknown.Combine(PlanEpisodeTermination.CombatEnded));
        Assert.Equal(
            PlanEpisodeTermination.Unknown,
            PlanEpisodeTermination.HorizonReached.Combine(PlanEpisodeTermination.Unknown));

        // ③ 死亡压过战斗结束。
        Assert.Equal(
            PlanEpisodeTermination.Died,
            PlanEpisodeTermination.CombatEnded.Combine(PlanEpisodeTermination.Died));
    }

    /// <summary>
    /// **`Oracle` 样本必须说清自己的窗口怎么结束的。**
    ///
    /// <para>
    /// 证据等级与终止档是两维，但一维说"这个标签是精确搜索得到的"、
    /// 另一维说"不知道窗口在哪结束"时，下游没有依据判断末端那笔 0
    /// 该不该当"没有未来"。这条不是降级证据，而是要求那条精确性**有出处**。
    /// </para>
    /// </summary>
    [Fact]
    public void AnOracleSampleMustStateHowItsWindowEnded()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();

        var unknown = BuildSample(state, PlanEvidenceLevel.Oracle, PlanEpisodeTermination.Unknown);
        Assert.Equal("an oracle sample must state how its window ended", unknown.Validate());

        // 说清了就通过（终局与截断都行——等级与终止档互不替代）。
        Assert.Null(BuildSample(state, PlanEvidenceLevel.Oracle, PlanEpisodeTermination.CombatEnded).Validate());
        Assert.Null(BuildSample(state, PlanEvidenceLevel.Oracle, PlanEpisodeTermination.HorizonReached).Validate());
    }

    /// <summary>
    /// **声称真终局的样本，末端补偿必须是零。**
    ///
    /// <para>
    /// 战斗都结束了，之后不可能还有收益——一条 `CombatEnded` 却带非零 `TerminalValue`
    /// 的样本自相矛盾。反方向（截断却带 0）不拦：战斗有可能正好在窗口内结束，
    /// 那种 0 是真的；它靠 `Termination` 如实标注 + 下游读 `IsTerminalSample` 分辨。
    /// </para>
    /// </summary>
    [Fact]
    public void ATerminalSampleMustNotCarryANonZeroFutureValue()
    {
        var kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();

        var contradictory = new PlanSample(
            state,
            candidates: new[] { PlanAction.Wait(state.NowMs + 100) },
            candidateAtMs: new[] { state.NowMs },
            returnToGo: 100f,
            terminalValue: 50f,
            isFeasible: true,
            teacherNodeBudget: 1_000,
            horizonMs: state.NowMs + 600,
            stochasticScenario: new PlanStochasticScenario(0L, "test"),
            evidenceLevel: PlanEvidenceLevel.HighBudgetTeacher,
            termination: PlanEpisodeTermination.CombatEnded);

        Assert.Equal("a terminal sample must not carry a non-zero future value", contradictory.Validate());
    }

    /// <summary>
    /// **`ToSample` 把终止档带进样本**（否则生产路径上的那三个字段永远是默认值）。
    /// </summary>
    [Fact]
    public void TheContractSampleCarriesTheTermination()
    {
        var kernel = new BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 600;
        var label = PlanTeacher.Label(kernel, start, horizon, PlanOracleLimits.Small, buffer);
        Assert.True(label.IsUsable);

        var sample = PlanTeacher.ToSample(kernel, start, label, horizon, PlanOracleLimits.Small.NodeBudget);

        Assert.Equal(label.Termination, sample.Termination);
        // 生产路径上这条样本必须自洽（形状检查会拒收 Oracle+Unknown）。
        Assert.Null(sample.Validate());
    }

    /// <summary>
    /// **滚动教师逐段合并终止档**：只看最后一段会让中间某段被剪过枝这件事消失，
    /// 而它之后的每一段都建立在一条没搜完的末端上。
    /// </summary>
    [Fact]
    public void TheRollingTeacherCombinesTheTerminationAcrossSegments()
    {
        var kernel = new BardPlanningKernel(60_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var trajectory = new PlanStep[256];
        var label = PlanRollingTeacher.LabelRolling(
            kernel, start,
            segmentHorizonMs: 1_200,
            segmentCount: 3,
            PlanOracleLimits.Small,
            buffer,
            trajectory);

        Assert.True(label.IsUsable);
        // 三段各 1 200ms，总长 3 600ms，远早于战斗终点 60 000ms：整份标签是截断。
        Assert.Equal(PlanEpisodeTermination.HorizonReached, label.Termination);
        Assert.False(label.IsTerminalSample);
        // **滚动不是多次独立续跑**：段与段串起来，算一次 rollout。
        Assert.Equal(1, label.RolloutCount);
        Assert.True(float.IsNaN(label.ReturnToGoVariance));
    }

    // 用手给的数造一条标签（`Aggregate` 的输入；不跑搜索，只看合并算术）。
    private static PlanTeacherLabel MakeLabel(
        in PlannerState state,
        float returnToGo,
        PlanTeacherConfidence confidence,
        PlanEpisodeTermination termination) => new(
            StateKey: state.ComputeCheapKey(),
            AtMs: state.NowMs,
            ReturnToGo: returnToGo,
            Confidence: confidence,
            ExpandedNodes: 10,
            StepCount: 1)
        {
            Termination = termination,
            RolloutCount = 1,
            ReturnToGoVariance = float.NaN
        };

    // 造一条形状合法、只有证据等级与终止档在变的样本。
    private static PlanSample BuildSample(
        in PlannerState state,
        PlanEvidenceLevel evidence,
        PlanEpisodeTermination termination) => new(
            state,
            candidates: new[] { PlanAction.Wait(state.NowMs + 100) },
            candidateAtMs: new[] { state.NowMs },
            returnToGo: 100f,
            terminalValue: float.NaN,
            isFeasible: true,
            teacherNodeBudget: 1_000,
            horizonMs: state.NowMs + 600,
            stochasticScenario: new PlanStochasticScenario(0L, "test"),
            evidenceLevel: evidence,
            termination: termination);
}
