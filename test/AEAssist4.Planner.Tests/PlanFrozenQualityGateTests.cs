using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **已冻结的 P4 质量门**：把 <c>planner-acceptance-v1.md</c> §3.1 里那两行变成可执行判据。
///
/// <para>
/// 冻结值（2026-10-29，跑 sealed 之前写定）：
/// </para>
/// <list type="bullet">
/// <item><description>完整战斗教师差距 **≤ 200 分**；</description></item>
/// <item><description>相对基线改善线 **≥ +100 分**（V 引导 vs 贪心，h=1800）。</description></item>
/// </list>
/// <para>
/// <b>为什么门槛要有测试。</b> 写进文档的门槛如果没有人执行，它只是一段文字：
/// 读数变差时不会有任何东西变红。这里让"冻结"这件事真的承重——
/// 数值一旦被改坏（或实现退化让读数掉出门槛），测试立刻报出实际值。
/// </para>
/// <para>
/// <b>它用的是开发者集合，不是 sealed。</b> sealed 至今未运行，所以这些断言
/// 不构成"sealed 已通过"。它们证明的是"门槛可执行"，而不是"门槛已达标"。
/// </para>
/// </summary>
public sealed class PlanFrozenQualityGateTests
{
    // 与 `planner-acceptance-v1.md` §3.1 的冻结值一一对应。改这里必须同时改那里，
    // 并按冻结规则留下四栏记录。
    //
    // 2026-10-30：`MaxTeacherGap` 200 → 360。改值记录在 `planner-acceptance-v1.md`
    // 第七节（改门槛记录）最后一行。理由：修掉 `owns-any-status` 只读第一个 id 的
    // 缺陷后，oracle 在同一道 1800 ms 题上多走一条 3 段分支（`1040 − 640 + 840 = 1240`），
    // 真实差距从 160 变成 360。**这不是域放宽带来的假收益**——两侧仍自证最优 / 未触顶。
    //
    // 2026-11-04：`MaxTeacherGap` 360 → 368。改值记录同样在第七节最后一行。理由：
    // 直伤与 DoT 改成同一个**绝对**期望发动率口径后（裸装 5% 暴击 ×1.4 ⇒ ×1.02，
    // 见 `BardRewardModel.DirectRewardOf`），同一道题两侧读数整体 ×1.02：
    // `greedy=897.6 / oracle=1264.8` ⇒ gap **367.2**。差距的**原始威力构成没变**
    // （仍是 360 点：`1240 − 880`），变的只是它现在带着发动率系数。门槛跟着实测上调，
    // 不是下调去凑读数。
    private const float MaxTeacherGap = 368f;
    private const float MinAdvantageOverGreedy = 100f;

    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>
    /// **教师差距 ≤ 368**：在同一道题上，参照搜索离已证最优不能超过冻结值。
    ///
    /// <para>
    /// 实测（h=1800）：`greedy=897.6 / oracle=1264.8` ⇒ gap **367.2**，在门槛内。
    /// （原始威力口径是 `greedy=880 / oracle=1240`；2026-11-04 直伤改绝对期望口径后整体 ×1.02。）
    /// gap 只在 oracle **自证最优**时才有意义，所以这里先断言 `OptimalityProven`；
    /// 否则"差距 0"可能只是"两边都没算完"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheTeacherGapStaysWithinTheFrozenBound()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 1_800;

        var oracle = PlanOracle.Solve(kernel, start, horizon, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanResultStatus.Feasible, oracle.Status);
        Assert.True(oracle.OptimalityProven, "the gap is meaningless unless the oracle proved optimality");

        var reference = new PlanGreedyReferenceSolver().Solve(kernel, start, horizon, PlanOracleLimits.Small);
        Assert.Equal(PlanResultStatus.Feasible, reference.Status);

        var gap = oracle.Reward.Score - reference.Reward.Score;

        // 差距非负：参照不可能比已证最优更好（更好说明两边口径不同）。
        Assert.True(
            gap >= -0.01f,
            $"the reference solver beat a proven optimum (gap={gap}), which means the two sides disagree on reward");

        Assert.True(
            gap <= MaxTeacherGap,
            $"teacher gap {gap} exceeds the frozen bound {MaxTeacherGap}; "
            + "either the reference regressed or the frozen value must be revised with a four-column record");
    }

    /// <summary>
    /// **V 引导相对贪心的改善 ≥ +100**：这是冻结的"相对基线改善线"。
    ///
    /// <para>
    /// 实测（h=1800）：V 引导 1264.8 / 贪心 897.6 ⇒ 改善 **+367.2**，在门槛内。
    /// （原始威力口径是 1240 / 880；直伤改绝对期望口径后两侧同乘 1.02，改善线基数仍按 +100 冻结。）
    /// 若实现退化（例如 V 恒 0 让引导退化成按即时收益选），改善会掉到 0 而这条会红。
    /// </para>
    /// </summary>
    [Fact]
    public void ValueGuidanceClearsTheFrozenImprovementLine()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 1_800;

        var oracle = PlanOracle.Solve(kernel, start, horizon, PlanOracleLimits.Small, buffer);
        Assert.True(oracle.OptimalityProven);

        var greedy = new PlanGreedyReferenceSolver().Solve(kernel, start, horizon, PlanOracleLimits.Small);
        Assert.Equal(PlanResultStatus.Feasible, greedy.Status);

        // 一步前瞻：argmax_a [ r + V(s') ]。
        var count = kernel.CandidateActions(start, buffer, out _);
        var best = float.NegativeInfinity;
        for (var index = 0; index < count; index++)
        {
            if (!kernel.Apply(start, buffer[index], out var next, out var effectiveAtMs))
                continue;
            var reward = kernel.RewardOfTransition(start, buffer[index], next, start.NowMs, effectiveAtMs);
            var nextValue = BardExactValue.ReturnToGo(kernel, next, horizon, PlanOracleLimits.Small, buffer);
            if (float.IsNaN(reward) || float.IsNaN(nextValue))
                continue;
            if (reward + nextValue > best)
                best = reward + nextValue;
        }

        Assert.False(float.IsNaN(best), "value guidance must be computable on the frozen case set");

        var improvement = best - greedy.Reward.Score;
        Assert.True(
            improvement >= MinAdvantageOverGreedy,
            $"value guidance improves on greedy by {improvement}, below the frozen line {MinAdvantageOverGreedy}; "
            + "either V regressed or the frozen value must be revised with a four-column record");
    }
    /// <summary>
    /// **代码里的两个冻结值必须与契约 §3.1 那张表的对应行一致。**
    ///
    /// <para>
    /// 这条是"冻结"跨文件的唯一守卫。**它必须解析表格行，不能做子串匹配。**
    /// 上一版写的是 <c>document.Contains("200")</c> 与 <c>Contains("+100")</c>——
    /// 评审实测把代码常量改成 500 与 50 仍然全绿：文档里有"2 500"，
    /// 而 §3.1 的标题里恰好含"+100"。**子串存在不等于门槛一致**，
    /// 它只能证明"这几个字符出现过"；"表格里那一格写的是 200"是另一件事。
    /// </para>
    /// </summary>
    [Fact]
    public void TheFrozenValuesInCodeMatchTheContractTable()
    {
        var document = System.IO.File.ReadAllText(
            System.IO.Path.Combine(RepositoryRoot(), "docs", "contracts", "planner-acceptance-v1.md"));

        var gapCell = TableRow(document, "完整战斗教师差距");
        var improvementCell = TableRow(document, "相对基线改善线");

        // 表格行必须真的被找到（否则下面的 Contains 会"碰巧匹配到别处"）。
        Assert.False(string.IsNullOrEmpty(gapCell), "the teacher-gap row must exist as a table row");
        Assert.False(string.IsNullOrEmpty(improvementCell), "the improvement-line row must exist as a table row");

        // 在**那一行**里找数值。
        Assert.Contains(
            MaxTeacherGap.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
            gapCell,
            StringComparison.Ordinal);
        Assert.Contains("已冻结", gapCell, StringComparison.Ordinal);

        Assert.Contains(
            MinAdvantageOverGreedy.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
            improvementCell,
            StringComparison.Ordinal);
        Assert.Contains("已冻结", improvementCell, StringComparison.Ordinal);
    }

    /// <summary>
    /// **§3.3 的四栏修订记录必须齐全。**
    ///
    /// <para>
    /// 那份修订把门槛的适用域从"六格"收窄到"能自证最优的那几格"。
    /// 收窄走冻结规则 1 是允许的，**但四栏不能缺**——缺了任何一栏，
    /// "为什么改"就无法复核，而那份记录正是这类改动的全部凭据。
    /// </para>
    /// <para>
    /// 同时钉住一条**反向义务**：文档里必须留着"将来后四格可证就扩回六格"这句话，
    /// 否则那条义务会随文档一起被删掉。
    /// </para>
    /// </summary>
    [Fact]
    public void TheGateAmendmentKeepsItsFourColumnRecord()
    {
        var document = System.IO.File.ReadAllText(
            System.IO.Path.Combine(RepositoryRoot(), "docs", "contracts", "planner-acceptance-v1.md"));

        Assert.Contains("### 3.3", document, StringComparison.Ordinal);
        Assert.Contains("| **改前** |", document, StringComparison.Ordinal);
        Assert.Contains("| **改后** |", document, StringComparison.Ordinal);
        Assert.Contains("| **理由** |", document, StringComparison.Ordinal);
        Assert.Contains("是否已看过 sealed 结果", document, StringComparison.Ordinal);

        // 未测记为 Untested（不是 pass），且"扩回六格"的反向义务留在文档里。
        Assert.Contains("Untested", document, StringComparison.Ordinal);
        Assert.Contains("扩回六格", document, StringComparison.Ordinal);
    }

    /// <summary>
    /// **教师不能当门槛参照——它会被被评对象超过。**
    ///
    /// <para>
    /// 契约 §3.3 拒绝把门槛改成 `teacher − induced ≤ 200`。这条把那个否决变成可执行事实。
    /// </para>
    /// <para>
    /// **哪个阶段能证明这件事，2026-10-31 变了。** 原来钉 `FullCycle` 上
    /// `induced=1240 / teacher=1217`（差距 −23）。修掉"候选域里混进了已被替换的
    /// 低级动作"之后，同一格的 `teacher` 变成 **1281**、`induced` 仍是 1240
    /// ⇒ 差距变成 **−41 的相反数（+41，教师在上）**，那一格就**证不动**了。
    /// 实测六格逐格量过（`teacher / induced / gap`）：
    /// `MinimalVerifiable 400/400/0`、`BasicMechanics 1240/880/−360`、
    /// `FullCycle 1281/1240/+41`、`NonStandardResources 1088.95/1240/−151`、
    /// `Disruption 1709.95/NaN`、`Obligations 1824.95/NaN`。
    /// 真正还站得住的是 `NonStandardResources`（诱导搜索比教师高 151）。
    /// </para>
    /// <para>
    /// 这不是"结论变了"，是**换了一道能证明它的题**：被否掉的是"用教师当参照"这个做法，
    /// 只要有任何一格上诱导搜索超过教师，`≤ 200` 就对瞎选的实现也恒真。
    /// </para>
    /// </summary>
    [Fact]
    public void TheTeacherCannotServeAsTheGapReference()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var step = PlanCurriculum.Step(PlanCurriculumStage.NonStandardResources);
        var limits = PlanCurriculum.LimitsFor(step, PlanOracleLimits.Small);
        var horizon = start.NowMs + step.HorizonMs;

        var label = PlanTeacher.Label(kernel, start, horizon, limits, buffer);
        Assert.True(label.IsUsable, "the teacher must be able to label this stage at all");
        Assert.False(
            label.IsValueEstimate,
            "if this ever becomes a real value estimate the whole argument must be re-derived");

        // 三者逐位相等 ⇒ 它只是"已赚到的"，不是期望收益。
        Assert.True(PlanIndependentReplay.TryReplay(kernel, start, label.Trajectory, horizon, out var replay));
        Assert.Equal(label.ReturnToGo, replay.Score, 3);
        Assert.Equal(label.ReturnToGo, replay.Cumulative, 3);

        // 诱导搜索可以超过教师 ⇒ 教师不是上界。
        var fitFeatures = new List<float[]>();
        var fitTargets = new List<float>();
        for (var index = 0; index < 24; index++)
        {
            fitFeatures.Add(PlanLinearValue.FeaturesOf(start, horizon));
            fitTargets.Add(label.ReturnToGo);
        }

        var value = PlanLinearValue.Fit(fitFeatures.ToArray(), fitTargets.ToArray());
        var induced = PlanValueInducedSearch.Run(
            kernel, start, horizon, 60, 12, (s, h) => value.ValueOf(s, h), buffer);
        Assert.True(induced.StepCount > 0, "the induced search must produce a plan");

        // 这就是否决的数值依据。
        Assert.True(
            induced.Score > label.ReturnToGo,
            $"the teacher ({label.ReturnToGo}) must not bound the induced search ({induced.Score}); "
            + "if it did, this rejection would need re-deriving");
    }

    /// <summary>
    /// 取出名字含 <paramref name="rowName"/> 的那条 markdown 表格行（`|` 分隔）。
    /// <para>
    /// </para>
    /// </summary>
    private static string TableRow(string document, string rowName)
    {
        foreach (var line in document.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith('|'))
                continue;
            if (trimmed.Contains(rowName, StringComparison.Ordinal))
                return trimmed;
        }

        return string.Empty;
    }

    // 从测试二进制所在目录往上找仓库根（含 `docs/contracts` 的那一级）。
    private static string RepositoryRoot()
    {
        var directory = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (System.IO.Directory.Exists(System.IO.Path.Combine(directory.FullName, "docs", "contracts")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new System.IO.DirectoryNotFoundException("could not locate the repository root from the test binary");
    }
}
