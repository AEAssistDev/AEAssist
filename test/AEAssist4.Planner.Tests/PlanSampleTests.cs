using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **样本形状**（<c>docs/contracts/planner-v1.md</c> "样本与产物"）。
///
/// <para>
/// 契约把样本字段逐项列了出来：状态、环境、契约、候选动作/目标/时间、<c>ReturnToGo</c>、
/// <c>TerminalValue</c>、可行性、教师预算、视界、随机场景（含 seed 与配对组标识）、证据等级。
/// 并明确要求"**样本是 P0 的形状、P3 的填写**：字段与类型在 P0 冻结，没有样本类型就等于没有标签契约"。
/// </para>
/// <para>
/// 所以这里测的不是"能不能跑"，而是**形状真的在**：每个契约点名的字段都能塞进去、都能读回来、
/// 且自检能把形状错的情形（候选与时刻不等长、未知视界、可行却没有标签）判出来。
/// </para>
/// </summary>
public sealed class PlanSampleTests
{
    // 造一个最小的自洽状态。
    private static PlannerState State()
    {
        var state = default(PlannerState);
        state.NowMs = 1_000;
        state.Hp = 90_000;
        state.MaxHp = 100_000;
        state.Versions = PlanStateVersions.Initial;
        return state;
    }

    // 造一条可用的契约快照。
    private static PlanConstraint Constraint() =>
        PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Soft, PlanConstraintOwnership.Automatic,
            subject: 42, startMs: 0, endMs: 10_000, source: "sample-fixture");

    // 造一条候选时刻给定的样本：候选动作条数跟着时刻条数走，其余字段都取自洽值。
    // 不可行且没有候选的样本：这是**合法**形状（教师算不出方案，无候选可说）。
    private static PlanSample WithInfeasibleEmptyCandidates() =>
        new(
            State(),
            ReadOnlyMemory<PlanAction>.Empty,
            ReadOnlyMemory<long>.Empty,
            returnToGo: float.NaN,
            terminalValue: float.NaN,
            isFeasible: false,
            teacherNodeBudget: 0,
            horizonMs: 30_000,
            stochasticScenario: PlanStochasticScenario.None,
            evidenceLevel: PlanEvidenceLevel.Heuristic);

    private static PlanSample WithCandidateTimes(params long[] times)
    {
        var candidates = new PlanAction[times.Length];
        for (var index = 0; index < candidates.Length; index++)
            candidates[index] = PlanAction.Of(100 + index, PlanActionKind.Gcd, PlanTarget.Self);

        return new PlanSample(
            State(),
            candidates,
            times,
            returnToGo: 1f,
            terminalValue: 0f,
            isFeasible: true,
            teacherNodeBudget: 1,
            horizonMs: 30_000,
            stochasticScenario: PlanStochasticScenario.None,
            evidenceLevel: PlanEvidenceLevel.Model);
    }

    /// <summary>契约点名的字段全部在场，且值能按原样读回（没有静默补齐、没有改单位）。</summary>
    [Fact]
    public void SampleCarriesEveryContractField()
    {
        var candidates = new[]
        {
            PlanAction.Of(100, PlanActionKind.Gcd, PlanTarget.Self),
            PlanAction.Of(200, PlanActionKind.Ogcd, PlanTarget.EnemyOf(9_001u, 2))
        };
        var times = new long[] { 2_500, 2_600 };

        var sample = new PlanSample(
            State(),
            candidates,
            times,
            returnToGo: 750.5f,
            terminalValue: 12.25f,
            isFeasible: true,
            teacherNodeBudget: 250_000,
            horizonMs: 30_000,
            stochasticScenario: new PlanStochasticScenario(Seed: 12_345, PairingId: "pair-7"),
            evidenceLevel: PlanEvidenceLevel.HighBudgetTeacher,
            constraints: new[] { Constraint() });

        // 状态与环境。
        Assert.Equal(1_000, sample.State.NowMs);
        // 契约快照。
        Assert.Single(sample.Constraints.ToArray());
        Assert.Equal(PlanConstraintKind.ActionBan, sample.Constraints.Span[0].Kind);
        // 候选动作/目标/时间。
        Assert.Equal(2, sample.Candidates.Length);
        Assert.Equal(2, sample.CandidateAtMs.Length);
        Assert.Equal(PlanTargetKind.Enemy, sample.Candidates.Span[1].Target.Kind);
        Assert.Equal(2_500, sample.CandidateAtMs.Span[0]);
        // 两个标签量各自独立。
        Assert.Equal(750.5f, sample.ReturnToGo, 4);
        Assert.Equal(12.25f, sample.TerminalValue, 4);
        Assert.True(sample.HasLabels);
        // 可行性 / 教师预算 / 视界。
        Assert.True(sample.IsFeasible);
        Assert.Equal(250_000, sample.TeacherNodeBudget);
        Assert.Equal(30_000, sample.HorizonMs);
        // 随机场景（seed + 配对组标识）。
        Assert.Equal(12_345, sample.StochasticScenario.Seed);
        Assert.Equal("pair-7", sample.StochasticScenario.PairingId);
        Assert.True(sample.StochasticScenario.IsDeclared);
        // 证据等级。
        Assert.Equal(PlanEvidenceLevel.HighBudgetTeacher, sample.EvidenceLevel);

        Assert.Null(sample.Validate());
    }

    /// <summary>候选与可用时刻必须一一对应：少一个就无法回答"这个动作什么时候能打"。</summary>
    [Fact]
    public void CandidateTimesMustMatchCandidates()
    {
        var sample = new PlanSample(
            State(),
            new[] { PlanAction.Of(100, PlanActionKind.Gcd, PlanTarget.Self) },
            new long[] { 2_500, 2_600 },
            returnToGo: 1f,
            terminalValue: 0f,
            isFeasible: true,
            teacherNodeBudget: 1,
            horizonMs: 30_000,
            stochasticScenario: PlanStochasticScenario.None,
            evidenceLevel: PlanEvidenceLevel.Model);

        Assert.NotNull(sample.Validate());
    }

    /// <summary>候选时刻未知即形状错：未知时刻不能参与"什么时候能打"这个判断。</summary>
    [Fact]
    public void UnknownCandidateTimeIsAValidationError()
    {
        var sample = WithCandidateTimes(PlannerClock.UnknownMs);

        var message = sample.Validate();
        Assert.NotNull(message);
        // 消息必须点名"未知"，而不是笼统的形状错——否则和乱序那条分不开。
        Assert.Contains("known instant", message, StringComparison.Ordinal);
        Assert.Contains("index 0", message, StringComparison.Ordinal);
        Assert.DoesNotContain("non-decreasing", message, StringComparison.Ordinal);
    }

    /// <summary>
    /// 候选时刻必须**非降**：时刻与候选是同一对，回退就让这一对失去意义。
    /// 关系取非降而非严格递增，因为同一刻可以有两个候选；所以这里也顺带钉住"回退才报错"。
    /// </summary>
    [Fact]
    public void OutOfOrderCandidateTimesAreAValidationError()
    {
        // 2_600 之后回到 2_500：教师记录顺序回退。
        var sample = WithCandidateTimes(2_500, 2_600, 2_500);

        var message = sample.Validate();
        Assert.NotNull(message);
        // 消息必须点名乱序，并指出是哪一格。
        Assert.Contains("non-decreasing", message, StringComparison.Ordinal);
        Assert.Contains("index 2", message, StringComparison.Ordinal);
        // 与"未知时刻"那条必须是两个不同的缺陷，不能共用一句话。
        Assert.DoesNotContain("known instant", message, StringComparison.Ordinal);

        // **一格毫秒的回退也是回退。** 上面那组差 100 ms，于是"< previous - 1"这种带容差的
        // 写法照样能过——我实测过，改完仍是全绿。关系是"非降"，没有任何容差，
        // 所以边界要单独钉在 1 ms 上。
        var offByOne = WithCandidateTimes(2_500, 2_501, 2_500);
        var tightMessage = offByOne.Validate();
        Assert.NotNull(tightMessage);
        Assert.Contains("non-decreasing", tightMessage, StringComparison.Ordinal);
        Assert.Contains("index 2", tightMessage, StringComparison.Ordinal);

        // 反方向：前进 1 ms 必须通过，否则上面那条可以靠"要求严格递增"作弊。
        Assert.Null(WithCandidateTimes(2_500, 2_501, 2_502).Validate());
    }

    /// <summary>
    /// **良形样本通过**：非降关系允许相等，所以同一刻并列两个候选不是错。
    /// 这一条同时守住"选非降而不是严格递增"的决定——若改成严格递增，这里会红。
    /// </summary>
    [Fact]
    public void WellFormedSampleWithTiedInstantsPasses()
    {
        // 5_000 两次并列（两发 oGCD 同时就绪），之后 5_100，再回到相等。
        var sample = WithCandidateTimes(5_000, 5_000, 5_100, 5_100);
        Assert.Null(sample.Validate());

        // **空候选只在"不可行"时才算良形。**
        //
        // 原来这里写"空候选也算良形（不可行样本、教师没给候选）"，但 helper 用的是
        // `isFeasible: true`——一个**可行**样本声称"教师没给候选"是自相矛盾的：
        // 可行性判定本身就建立在候选域上。P3 第四次评审 N4 的整改把这个矛盾暴露了出来。
        Assert.NotNull(WithCandidateTimes().Validate());
        Assert.Null(WithInfeasibleEmptyCandidates().Validate());

        // 单条候选没有可比的对，恒为良形。
        Assert.Null(WithCandidateTimes(5_000).Validate());
    }

    /// <summary>
    /// **未知不是零**：教师没跑时两个标签量都是 <c>NaN</c>，此时 <see cref="PlanSample.HasLabels"/> 为假。
    /// 训练侧不得把它当 0 拟合——"还没算"与"确实是零"是两件事。
    /// </summary>
    [Fact]
    public void UnknownLabelsAreNaNNotZero()
    {
        var sample = new PlanSample(
            State(),
            ReadOnlyMemory<PlanAction>.Empty,
            ReadOnlyMemory<long>.Empty,
            returnToGo: float.NaN,
            terminalValue: float.NaN,
            isFeasible: false,
            teacherNodeBudget: 0,
            horizonMs: 30_000,
            stochasticScenario: PlanStochasticScenario.None,
            evidenceLevel: PlanEvidenceLevel.Heuristic);

        Assert.False(sample.HasLabels);
        Assert.True(float.IsNaN(sample.ReturnToGo));
        Assert.True(float.IsNaN(sample.TerminalValue));
        Assert.NotEqual(0f, sample.ReturnToGo);
        // 不可行的样本可以没有标签（教师也没算出来），这仍然自洽。
        Assert.Null(sample.Validate());
    }

    /// <summary>可行样本必须两个标签都有：只填一个会让"末端确实为零"与"还没算"混淆。</summary>
    [Fact]
    public void FeasibleSampleMustCarryBothLabels()
    {
        var sample = new PlanSample(
            State(),
            ReadOnlyMemory<PlanAction>.Empty,
            ReadOnlyMemory<long>.Empty,
            returnToGo: 100f,
            terminalValue: float.NaN,
            isFeasible: true,
            teacherNodeBudget: 10,
            horizonMs: 30_000,
            stochasticScenario: PlanStochasticScenario.None,
            evidenceLevel: PlanEvidenceLevel.Oracle);

        Assert.False(sample.HasLabels);
        Assert.NotNull(sample.Validate());
    }

    /// <summary>视界必须是已知时刻：未知视界让"还剩多少未来"无从定义。</summary>
    [Fact]
    public void UnknownHorizonIsAValidationError()
    {
        var sample = new PlanSample(
            State(),
            ReadOnlyMemory<PlanAction>.Empty,
            ReadOnlyMemory<long>.Empty,
            returnToGo: 0f,
            terminalValue: 0f,
            isFeasible: false,
            teacherNodeBudget: 0,
            horizonMs: PlannerClock.UnknownMs,
            stochasticScenario: PlanStochasticScenario.None,
            evidenceLevel: PlanEvidenceLevel.Model);

        Assert.NotNull(sample.Validate());
    }

    /// <summary>四个证据等级都能进样本（等级是样本属性，不是可选标注）。</summary>
    [Fact]
    public void EveryEvidenceLevelIsRepresentable()
    {
        foreach (var level in Enum.GetValues<PlanEvidenceLevel>())
        {
            var sample = new PlanSample(
                State(),
                ReadOnlyMemory<PlanAction>.Empty,
                ReadOnlyMemory<long>.Empty,
                returnToGo: 0f,
                terminalValue: 0f,
                isFeasible: true,
                teacherNodeBudget: 1,
                horizonMs: 1_000,
                stochasticScenario: PlanStochasticScenario.None,
                evidenceLevel: level);

            Assert.Equal(level, sample.EvidenceLevel);
            Assert.Contains(level.ToString(), sample.Describe(), StringComparison.Ordinal);
        }
    }

    /// <summary>摘要串是稳定文本（数值按不变文化）；同输入两次相同。</summary>
    [Fact]
    public void DescribeIsStable()
    {
        var sample = new PlanSample(
            State(),
            ReadOnlyMemory<PlanAction>.Empty,
            ReadOnlyMemory<long>.Empty,
            returnToGo: 1.5f,
            terminalValue: 0.25f,
            isFeasible: true,
            teacherNodeBudget: 7,
            horizonMs: 5_000,
            stochasticScenario: new PlanStochasticScenario(3, "pair-1"),
            evidenceLevel: PlanEvidenceLevel.Oracle);

        Assert.Equal(sample.Describe(), sample.Describe());
        Assert.Contains("pair-1", sample.Describe(), StringComparison.Ordinal);
    }

    /// <summary>未声明的随机场景与"seed 为 0 的已声明场景"必须分得开（空洞默认值不算声明）。</summary>
    [Fact]
    public void UndeclaredStochasticScenarioIsDistinctFromDeclared()
    {
        Assert.False(PlanStochasticScenario.None.IsDeclared);
        Assert.True(new PlanStochasticScenario(0, "pair-0").IsDeclared);
        Assert.NotEqual(PlanStochasticScenario.None, new PlanStochasticScenario(0, "pair-0"));
    }
}
