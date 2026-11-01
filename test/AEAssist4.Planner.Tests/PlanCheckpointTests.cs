using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **checkpoint suffix 的 null-test**：计划 §P3 第 6 条
/// "checkpoint suffix 与从头重放做 null-test 后再用于提速"。
///
/// <para>
/// 在此之前"checkpoint 定义"在全仓 `grep Checkpoint` 是 **0 命中**——
/// 那一格的缺口不是"字段没齐"，是**没有任何东西在证明"跳过前面"是安全的**。
/// 而提速的全部诱惑就在跳过：如果实现里带着轨迹长度的隐式依赖，
/// suffix 的值会与从头重放**静默不同**，读数上只表现为"学生学不好"。
/// </para>
/// </summary>
public sealed class PlanCheckpointTests
{
    /// <summary>
    /// **真实诗人域上，任意切点处的 suffix 都与"从头重放到该处之后"逐位一致。**
    ///
    /// <para>
    /// 判据是 `delta == 0`（容差 0.01）。这一条同时守住两件事：
    /// ① 被跳过的部分只通过**状态**影响后面；② 两侧用同一个 Score 算式
    /// （累计收益 + 视界剩余 + 截断补偿）。
    /// </para>
    /// <para>
    /// <b>我第一版的判据是错的</b>：拿 `SuffixScore` 去比 `FullReplayScore`，
    /// 于是 delta 随 k 线性增长（k=2 差 160、k=4 差 320……正好是被跳过的收益）。
    /// 正确的对象是"全程分 − 前缀累计收益"，即**从 checkpoint 那一刻起**的收益。
    /// </para>
    /// </summary>
    [Fact]
    public void SuffixReplayAgreesWithFullReplayOnTheRealDomain()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizonMs = start.NowMs + 12_000;
        var label = PlanTeacher.Label(kernel, start, horizonMs, PlanOracleLimits.Small, buffer);

        Assert.True(label.IsUsable);
        Assert.True(label.Trajectory.Length > 4, "the fixture needs a trajectory long enough to cut");

        for (var cut = 0; cut <= label.Trajectory.Length; cut++)
        {
            var verdict = PlanCheckpoint.CheckSuffix(kernel, start, label.Trajectory, cut, horizonMs);

            Assert.True(verdict.IsComparable, $"cut={cut}: the verdict must be comparable");
            Assert.Equal(label.Trajectory.Length - cut, verdict.SuffixStepCount);
            Assert.True(
                verdict.AgreesWithin(0.01f),
                $"cut={cut}: suffix replay must agree with the full replay, delta={verdict.Delta}");
        }
    }

    /// <summary>
    /// **不可比时不冒充通过**——反例护栏。
    ///
    /// <para>
    /// 一个"读不出就返回 0 差值"的实现能让上面那条恒绿，而它在"真的分叉"时
    /// 完全无效。这条钉两件事：
    /// </para>
    /// <list type="number">
    /// <item><description>越界的切点被判不可用（不是"差值为 0"）；</description></item>
    /// <item><description>被篡改的轨迹（末步错误）被判不可用，而不是给出一个有限的差值。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void AnUnusableCheckpointDoesNotPretendToAgree()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizonMs = start.NowMs + 6_000;
        var label = PlanTeacher.Label(kernel, start, horizonMs, PlanOracleLimits.Small, buffer);
        Assert.True(label.IsUsable);

        // ① 越界切点。
        var outOfRange = PlanCheckpoint.CheckSuffix(
            kernel, start, label.Trajectory, label.Trajectory.Length + 1, horizonMs);
        Assert.False(outOfRange.IsComparable);
        Assert.False(outOfRange.AgreesWithin(0.01f));

        // ② 篡改：把最后一步换成"推进到一个不可能的时刻"，重放必须拒绝。
        var tampered = label.Trajectory.ToArray();
        var lastIndex = Array.FindLastIndex(tampered, static step => step.IsAdvance);
        if (lastIndex >= 0)
        {
            tampered[lastIndex] = PlanStep.Advance(horizonMs + 60_000);
            var bad = PlanCheckpoint.CheckSuffix(kernel, start, tampered, 0, horizonMs);
            Assert.False(bad.IsComparable, "a trajectory that cannot be replayed must not report a delta");
            Assert.False(bad.AgreesWithin(0.01f));
        }
    }
    /// <summary>
    /// **推进步的被动收益不能用 `default(PlanAction)` 冒充"没有动作"**。
    ///
    /// <para>
    /// P3 第五次评审 B1 的修复用 `RewardOfTransition(state, default, nextState, from, to)`
    /// 取跨过区间的被动收益。而 `TransitionReward` 里有一行
    /// `action.IsWait ? 0f : DirectRewardOf(action.ActionId, toMs)`——
    /// **它真的会读 `ActionId`**。`default(PlanAction)` 的 `ActionId` 是 0，
    /// 而 `BardAction.BurstShot` 恰好是枚举 0（这个仓库里记录过的陷阱）。
    /// </para>
    /// <para>
    /// 判据：推进步的收益必须与"用一个**显式的 `Wait` 动作**"算出来的**完全相同**
    /// ——`Wait` 是诚实的"没有动作"，`DirectRewardOf` 对它返回 0。
    /// 若两者不等，说明 `default` 泄漏成了某个真实动作。
    /// </para>
    /// </summary>
    [Fact]
    public void ADvanceEdgeRewardMatchesAnExplicitWait()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        // 挂一条 DoT，让"纯推进"真的有被动收益。
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var seeded = start;
        var count = kernel.CandidateActions(seeded, buffer, out _);
        for (var index = 0; index < count; index++)
        {
            if (buffer[index].ActionId != 7_406 || buffer[index].Target.Enemy.IsNone)
                continue;

            kernel.Apply(seeded, buffer[index], out var afterDot, out _);
            seeded = afterDot;
            break;
        }

        var advanced = seeded;
        advanced.AdvanceTo(seeded.NowMs + 3_000);

        var withDefault = kernel.RewardOfTransition(seeded, default, advanced, seeded.NowMs, seeded.NowMs + 3_000);
        var withWait = kernel.RewardOfTransition(
            seeded, PlanAction.Wait(seeded.NowMs + 3_000), advanced, seeded.NowMs, seeded.NowMs + 3_000);

        Assert.True(withDefault > 0f, "the fixture must have passive reward, otherwise this test is vacuous");
        Assert.Equal(withWait, withDefault, 3);
    }
    /// <summary>
    /// **第二个重放器独立算出的分数与标签一致**（P3 第六次评审要求的"有分辨力的对照"）。
    ///
    /// <para>
    /// 评审的判决：`CheckSuffix` 是同义反复——两侧都由**同一个** `TryReplay` 算出，
    /// 而 `prefixReward + suffixReward ≡ fullReward` 恒成立。
    /// 证据：把 `suffixScore := remainingScore` → 424 全绿。
    /// </para>
    /// <para>
    /// 要让"两侧相等"变成信息，它们必须经由**不同的代码路径**。
    /// <see cref="PlanIndependentReplay"/> 就是那条路径：推进步用 `AdvanceTo` 直接跳时刻，
    /// 而不是走 `AdvanceToNextEvent` 再校验落点。
    /// </para>
    /// <para>
    /// 判据：独立重放得到的分数必须与标签的 `ReturnToGo` **逐位相同**。
    /// 这一条**不可能**因为同一个等式被重排而恒真——它调的是完全不同的代码。
    /// </para>
    /// </summary>
    [Fact]
    public void TheIndependentReplayAgreesWithTheLabel()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizonMs = start.NowMs + 12_000;
        var label = PlanTeacher.Label(kernel, start, horizonMs, PlanOracleLimits.Small, buffer);
        Assert.True(label.IsUsable);

        Assert.True(
            PlanIndependentReplay.TryReplay(kernel, start, label.Trajectory, horizonMs, out var independent),
            "the independent replay must be able to replay the label's trajectory");

        Assert.True(independent.IsUsable);
        Assert.Equal(label.StepCount, independent.StepCount);
        Assert.Equal(label.ReturnToGo, independent.Score, 2);
    }

    /// <summary>
    /// **独立重放器是第二份实现，不是第一个的副本**——判据是"它自己算得出分数"。
    ///
    /// <para>
    /// 我第一版这条测试想用"推进到一个非事件时刻"证明两者行为不同：
    /// 第一个重放器走 `AdvanceToNextEvent` 会拒绝、独立重放器用 `AdvanceTo` 会接受。
    /// **实测两者都拒绝**——因为跳到 3 777ms 之后 `HorizonScore` 读不出，
    /// 独立重放器同样判定"不可用"。那是我对它的设计假设错了，不是它坏了。
    /// </para>
    /// <para>
    /// 所以这条改成钉**更有意义的一件事**：独立重放器必须能**自己**把一条真轨迹
    /// 算出一个分数，且那个分数与标签一致。它与第一个的差异在于代码路径
    /// （`AdvanceTo` 直接跳 vs `AdvanceToNextEvent` 校验落点），
    /// 而不在于"对同一输入的接受与否"——在**合法轨迹**上两者本来就该一致，
    /// 这正是 null-test 想要的结论。
    /// </para>
    /// <para>
    /// 而"它确实是第二份代码"这件事**无法用行为测试证明**（行为相同才是对的）——
    /// 那只能靠代码审查。如实登记这个局限。
    /// </para>
    /// </summary>
    [Fact]
    public void TheIndependentReplayComputesTheScoreItself()
    {
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizonMs = start.NowMs + 12_000;
        var label = PlanTeacher.Label(kernel, start, horizonMs, PlanOracleLimits.Small, buffer);
        Assert.True(label.IsUsable);

        Assert.True(PlanIndependentReplay.TryReplay(kernel, start, label.Trajectory, horizonMs, out var independent));
        Assert.True(independent.IsUsable);

        // 它的分数必须 ≥ 累计收益：`Score = 累计 + 视界剩余 + 截断补偿`，
        // 而后两项今天在可评分末端上恒为 0（`Score ≡ Cumulative` 是结构必然，
        // 见 P3 第五次评审的发现）。所以这一格只能钉"不矛盾"，钉不住"后两项进了"。
        Assert.True(independent.Score >= independent.Cumulative - 0.001f);

        // 而它的分数与标签一致——这是 null-test 要的结论。
        Assert.Equal(label.ReturnToGo, independent.Score, 2);
    }}
