using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 等待生成器与动作域（<c>docs/contracts/planner-v1.md</c> "动作与等待"）：
/// 等待是一等动作，但只围绕**有意义事件**生成，绝不毫秒穷举。
///
/// <para>
/// "不毫秒穷举"不是性能优化，而是正确性：如果等待能在任意毫秒产生，搜索的最优解会把决策推迟到
/// 一个没有机制依据的时刻，而那个时刻在真实执行时根本不存在（宿主只在帧上决策）。
/// 所以这里既要测"该生成的都生成了"，也要测"没理由的一个都不生成"。
/// </para>
/// </summary>
public sealed class PlanWaitGeneratorTests
{
    /// <summary>视界候选永远存在：它是"到此为止"这个必须可被比较的选择。</summary>
    [Fact]
    public void HorizonIsAlwaysACandidate()
    {
        Span<PlanAction> actions = stackalloc PlanAction[PlanCapacity.WaitCandidates];
        Span<PlanWaitReason> reasons = stackalloc PlanWaitReason[PlanCapacity.WaitCandidates];

        var candidates = PlanWaitGenerator.Generate(0, 30_000, [], actions, reasons);

        Assert.Equal(1, candidates.Count);
        Assert.False(candidates.Truncated);
        Assert.Equal(30_000, actions[0].WaitUntilMs);
        Assert.Equal(PlanWaitReason.Horizon, reasons[0]);
    }

    /// <summary>视界已经到达（或已过）时不产生任何候选。</summary>
    [Fact]
    public void NoCandidatesAtOrPastHorizon()
    {
        Span<PlanAction> actions = stackalloc PlanAction[PlanCapacity.WaitCandidates];
        Span<PlanWaitReason> reasons = stackalloc PlanWaitReason[PlanCapacity.WaitCandidates];

        var atHorizon = PlanWaitGenerator.Generate(30_000, 30_000, [], actions, reasons);
        var pastHorizon = PlanWaitGenerator.Generate(30_001, 30_000, [], actions, reasons);
        Assert.Equal(0, atHorizon.Count);
        Assert.Equal(0, pastHorizon.Count);
        Assert.False(atHorizon.Truncated);
        Assert.False(pastHorizon.Truncated);
    }

    /// <summary>只挑有意义时刻：乱序、重复、越界的输入被整理，且**不自己造时刻**。</summary>
    [Fact]
    public void OnlySuppliedInstantsBecomeCandidates()
    {
        Span<PlanAction> actions = stackalloc PlanAction[PlanCapacity.WaitCandidates];
        Span<PlanWaitReason> reasons = stackalloc PlanWaitReason[PlanCapacity.WaitCandidates];

        var instants = new[]
        {
            PlanWaitInstant.At(5_000, PlanWaitReason.NextReadiness),
            PlanWaitInstant.At(2_500, PlanWaitReason.NextExpiry),
            PlanWaitInstant.At(5_000, PlanWaitReason.ObligationDeadline), // 重复时刻
            PlanWaitInstant.At(0, PlanWaitReason.NextReadiness),          // 等于 now：不能等
            PlanWaitInstant.At(-100, PlanWaitReason.NextReadiness),       // 早于 now：不能等
            PlanWaitInstant.At(99_999, PlanWaitReason.NextReadiness),     // 越过视界：不能等
            // 未知时刻：At 会拒绝构造，所以这里直接造值来测生成器的健壮性
            // （机制可能把"读不到"的时刻原样送进来，生成器必须自己滤掉而不是算出一个数）。
            new PlanWaitInstant(PlannerClock.UnknownMs, PlanWaitReason.Horizon)
        };

        var candidates = PlanWaitGenerator.Generate(0, 10_000, instants, actions, reasons);

        // 两个有效时刻（2500、5000）+ 视界（10000）。
        Assert.Equal(3, candidates.Count);
        Assert.False(candidates.Truncated);
        var instantsOut = new long[candidates.Count];
        var copied = PlanWaitGenerator.CopyInstants(actions[..candidates.Count], instantsOut);
        Assert.Equal(3, copied);
        Assert.Equal(new long[] { 10_000, 2_500, 5_000 }, instantsOut);
    }

    /// <summary>同一时刻只产出一条候选，理由取更靠前的那个（数值序）。</summary>
    [Fact]
    public void DuplicateInstantKeepsSingleCandidateWithEarliestReason()
    {
        Span<PlanAction> actions = stackalloc PlanAction[PlanCapacity.WaitCandidates];
        Span<PlanWaitReason> reasons = stackalloc PlanWaitReason[PlanCapacity.WaitCandidates];

        var instants = new[]
        {
            PlanWaitInstant.At(4_000, PlanWaitReason.TransitionBoundary),
            PlanWaitInstant.At(4_000, PlanWaitReason.NextReadiness)
        };

        var candidates = PlanWaitGenerator.Generate(0, 10_000, instants, actions, reasons);

        Assert.Equal(2, candidates.Count);
        Assert.False(candidates.Truncated);
        // 先到的那个理由留下（TransitionBoundary 是第一个送进来的）。
        Assert.Equal(4_000, actions[1].WaitUntilMs);
        Assert.Equal(PlanWaitReason.TransitionBoundary, reasons[1]);
    }

    /// <summary>
    /// 产出有硬上界：候选过多时被裁剪，视界候选始终保留，**且裁剪必须可观测**。
    ///
    /// <para>
    /// 截断标志是这条契约的可执行部分：如果裁剪静默发生，"等待候选够多"就变成一个
    /// 无法反驳的假设——调用方没有任何办法知道"还有没有更多"。
    /// </para>
    /// </summary>
    [Fact]
    public void CandidateCountIsBoundedAndTruncationIsObservable()
    {
        Span<PlanAction> actions = stackalloc PlanAction[PlanCapacity.WaitCandidates];
        Span<PlanWaitReason> reasons = stackalloc PlanWaitReason[PlanCapacity.WaitCandidates];

        // 送 40 个有效时刻，远超 WaitCandidates。
        var instants = new PlanWaitInstant[40];
        for (var index = 0; index < instants.Length; index++)
            instants[index] = PlanWaitInstant.At(100L * (index + 1), PlanWaitReason.NextReadiness);

        var candidates = PlanWaitGenerator.Generate(0, 100_000, instants, actions, reasons);

        Assert.True(candidates.Count <= PlanCapacity.WaitCandidates);
        Assert.True(candidates.Truncated);
        var instantsOut = new long[candidates.Count];
        PlanWaitGenerator.CopyInstants(actions[..candidates.Count], instantsOut);
        Assert.Contains(100_000L, instantsOut);
    }

    /// <summary>输入规模也有上界：超过 <see cref="PlanCapacity.MeaningfulInstants"/> 的部分被忽略，
    /// 并且这件事必须通过截断标志暴露出来（不是悄悄丢）。</summary>
    [Fact]
    public void InputCountIsBoundedAndTruncationIsObservable()
    {
        Span<PlanAction> actions = stackalloc PlanAction[PlanCapacity.WaitCandidates];
        Span<PlanWaitReason> reasons = stackalloc PlanWaitReason[PlanCapacity.WaitCandidates];

        var instants = new PlanWaitInstant[PlanCapacity.MeaningfulInstants + 50];
        for (var index = 0; index < instants.Length; index++)
            instants[index] = PlanWaitInstant.At(index + 1, PlanWaitReason.NextReadiness);

        // 不抛、不越界，只是把超出部分忽略——但忽略本身要可观测。
        var candidates = PlanWaitGenerator.Generate(0, 1_000_000, instants, actions, reasons);
        Assert.True(candidates.Count <= PlanCapacity.WaitCandidates);
        Assert.True(candidates.Truncated);
    }

    /// <summary>
    /// **修复 18 的未测分支**：调用方给的缓冲比策略上限还小（这里只有 3 格）时，
    /// 多出来的更远时刻被丢掉，且 <c>Truncated</c> 为真。
    ///
    /// <para>
    /// 这是"缓冲不够"那条分支：它以前返回 <c>false</c> 然后被调用方 <c>continue</c> 掉，
    /// 于是"有 5 个时刻、只拿到 3 个"这件事完全看不到。
    /// </para>
    /// </summary>
    [Fact]
    public void UndersizedDestinationSpanTruncatesAndReportsIt()
    {
        Span<PlanAction> actions = stackalloc PlanAction[3];
        Span<PlanWaitReason> reasons = stackalloc PlanWaitReason[3];

        var instants = new[]
        {
            PlanWaitInstant.At(1_000, PlanWaitReason.NextReadiness),
            PlanWaitInstant.At(2_000, PlanWaitReason.NextReadiness),
            PlanWaitInstant.At(3_000, PlanWaitReason.NextReadiness),
            PlanWaitInstant.At(4_000, PlanWaitReason.NextReadiness),
            PlanWaitInstant.At(5_000, PlanWaitReason.NextReadiness)
        };

        var candidates = PlanWaitGenerator.Generate(0, 10_000, instants, actions, reasons);

        Assert.Equal(3, candidates.Count);
        Assert.True(candidates.Truncated);
        // 视界候选仍在 [0]（"到此为止"永远可选）。
        Assert.Equal(10_000, actions[0].WaitUntilMs);
        Assert.Equal(PlanWaitReason.Horizon, reasons[0]);
        // 最近的两个时刻被保留，更远的被丢掉。
        Assert.Equal(1_000, actions[1].WaitUntilMs);
        Assert.Equal(2_000, actions[2].WaitUntilMs);
    }

    /// <summary>空缓冲无安全降级：连"到此为止"都放不下时抛，而不是回一个空候选集。</summary>
    [Fact]
    public void EmptyDestinationSpanThrows()
    {
        // 用数组而非栈变量，才能把它们传进 Throw 的 lambda（Span 不能被 lambda 捕获）。
        var noActions = Array.Empty<PlanAction>();
        var noReasons = Array.Empty<PlanWaitReason>();
        var oneAction = new PlanAction[1];
        Assert.Throws<ArgumentException>(() => PlanWaitGenerator.Generate(0, 1_000, [], noActions, noReasons));
        Assert.Throws<ArgumentException>(() => PlanWaitGenerator.Generate(0, 1_000, [], oneAction, noReasons));
        // 只有 actions 有位置、reasons 没有：同样没有安全降级。
        Assert.Throws<ArgumentException>(() => PlanWaitGenerator.Generate(0, 1_000, [], noActions, new PlanWaitReason[1]));
    }

    /// <summary>等待是一等动作：它有种类、有终点，且不带目标。</summary>
    [Fact]
    public void WaitIsAFirstClassAction()
    {
        var wait = PlanAction.Wait(7_500);

        Assert.Equal(PlanActionKind.Wait, wait.Kind);
        Assert.True(wait.IsWait);
        Assert.False(wait.HasAction);
        Assert.Equal(7_500, wait.WaitUntilMs);
        Assert.Equal(PlanTargetKind.Self, wait.Target.Kind);
        Assert.Equal(0, wait.ActionId);
    }

    /// <summary>真实动作必须为正 id，且不能借用 Wait 种类；未知等待终点必须拒绝。</summary>
    [Fact]
    public void ActionConstructionRejectsAbuse()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanAction.Of(0, PlanActionKind.Gcd, PlanTarget.Self));
        Assert.Throws<ArgumentException>(() => PlanAction.Of(1, PlanActionKind.Wait, PlanTarget.Self));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanAction.Wait(PlannerClock.UnknownMs));

        var real = PlanAction.Of(1, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.True(real.HasAction);
        Assert.False(real.IsWait);
        Assert.Equal(PlannerClock.UnknownMs, real.WaitUntilMs);
    }

    /// <summary>五个动作种类都在域里：GCD / oGCD / 道具 / 药水 / 等待。</summary>
    [Fact]
    public void AllFiveActionKindsExist()
    {
        var kinds = Enum.GetValues<PlanActionKind>();
        Assert.Equal(5, kinds.Length);
        foreach (var kind in new[]
        {
            PlanActionKind.Gcd,
            PlanActionKind.Ogcd,
            PlanActionKind.Item,
            PlanActionKind.Potion,
            PlanActionKind.Wait
        })
        {
            Assert.Contains(kind, kinds);
        }
    }

    /// <summary>动作身份比较不含等待终点：同一动作等到不同时刻仍是同一动作（去重用）。</summary>
    [Fact]
    public void ActionIdentityExcludesWaitInstant()
    {
        var first = PlanAction.Of(42, PlanActionKind.Gcd, PlanTarget.Self);
        var second = PlanAction.Of(42, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.True(first.SameIdentityAs(second));

        var other = PlanAction.Of(43, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.False(first.SameIdentityAs(other));

        var otherKind = PlanAction.Of(42, PlanActionKind.Ogcd, PlanTarget.Self);
        Assert.False(first.SameIdentityAs(otherKind));
    }

    /// <summary>目标形式：自身/敌人/地面，且敌人身份带生命周期。</summary>
    [Fact]
    public void TargetFormsAreDistinct()
    {
        var self = PlanTarget.Self;
        Assert.Equal(PlanTargetKind.Self, self.Kind);
        Assert.True(self.Enemy.IsNone);
        Assert.False(self.HasPosition);

        var enemy = PlanTarget.EnemyOf(400u, 1);
        Assert.Equal(PlanTargetKind.Enemy, enemy.Kind);
        Assert.Equal(400u, enemy.Enemy.ObjectId);
        Assert.Equal(1, enemy.Enemy.LifecycleOrdinal);

        var ground = PlanTarget.GroundAt(12_345, -6_789);
        Assert.Equal(PlanTargetKind.Ground, ground.Kind);
        Assert.True(ground.HasPosition);
        Assert.Equal(12_345, ground.GroundXMilliYalms);
        Assert.Equal(-6_789, ground.GroundZMilliYalms);
    }

    /// <summary>非对应形式的目标字段被置零，而不是留着"看起来像真的"的残值。</summary>
    [Fact]
    public void NonApplicableTargetFieldsAreZeroed()
    {
        var enemy = PlanTarget.EnemyOf(400u, 1);
        Assert.Equal(0, enemy.GroundXMilliYalms);
        Assert.Equal(0, enemy.GroundZMilliYalms);

        var ground = PlanTarget.GroundAt(1_000, 2_000);
        Assert.Equal(PlanTargetId.None, ground.Enemy);
    }
}
