using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// 约束/许可/义务（<c>docs/contracts/planner-v1.md</c> "约束/许可/义务"）：
/// 冲突必须被**摆出来**而不是被裁掉，硬软不得互相冒充，归属决定谁能覆盖谁。
///
/// <para>
/// 这一族用例的全部价值在于对抗一种很自然的实现冲动：遇到矛盾就"挑一个、丢一个"。
/// 那样确实能得到可行解，但它是一个**被放宽过**的解，而调用方看不出来。
/// </para>
/// </summary>
public sealed class PlanConstraintTests
{
    /// <summary>硬禁令在窗口内生效、窗口外不生效（半开区间）。</summary>
    [Fact]
    public void HardBanAppliesInsideWindowOnly()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 42, startMs: 1_000, endMs: 2_000, source: "gcd-filler-ban"));

        Assert.True(set.IsProhibited(1_000, 42, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.True(set.IsProhibited(1_999, 42, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.False(set.IsProhibited(2_000, 42, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.False(set.IsProhibited(999, 42, PlanActionKind.Gcd, PlanTargetId.None));
        // 别的动作不受影响。
        Assert.False(set.IsProhibited(1_500, 43, PlanActionKind.Gcd, PlanTargetId.None));
    }

    /// <summary>软禁令不计入"禁止"，只计扣分次数：软硬不得互相冒充。</summary>
    [Fact]
    public void SoftBanDoesNotProhibit()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Soft, PlanConstraintOwnership.PlayerHeld,
            subject: 42, startMs: 0, endMs: 5_000, source: "player-preference"));

        Assert.False(set.IsProhibited(1_000, 42, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.Equal(1, set.CountSoftProhibitions(1_000, 42, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.Equal(0, set.CountSoftProhibitions(9_000, 42, PlanActionKind.Gcd, PlanTargetId.None));
    }

    /// <summary>类别禁令按动作种类命中，不按动作 id。</summary>
    [Fact]
    public void CategoryBanMatchesKind()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.CategoryBan, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: (int)PlanActionKind.Potion, startMs: 0, endMs: 120_000, source: "no-potion-phase"));

        Assert.True(set.IsProhibited(10_000, 999, PlanActionKind.Potion, PlanTargetId.None));
        Assert.False(set.IsProhibited(10_000, 999, PlanActionKind.Gcd, PlanTargetId.None));
    }

    /// <summary>目标禁令按生命周期序号命中：同一个 ObjectId 重生后不该继续被禁。</summary>
    [Fact]
    public void TargetBanUsesLifecycleOrdinal()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.TargetBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 1, startMs: 0, endMs: 60_000, source: "dot-blacklist-add"));

        var first = PlanTargetId.For(400u, 1);
        Assert.True(set.IsProhibited(10_000, 100, PlanActionKind.Gcd, first));
        Assert.False(set.IsProhibited(10_000, 100, PlanActionKind.Gcd, first.NextLifecycle()));
    }

    /// <summary>
    /// 窗口禁令：这个窗口里不许发起**任何动作**，但**等待仍然合法**。
    ///
    /// <para>
    /// 这条是契约专门点名的一格：等待不是"动作选择"，禁掉它会让窗口内变成零合法动作，
    /// 于是"这段时间只能不打"被误判成不可行。需要"连等待都不许"用
    /// <see cref="PlanConstraintKind.ActionLock"/>（下一条用例）。
    /// </para>
    /// </summary>
    [Fact]
    public void WindowBanBlocksActionsButNotWaits()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.WindowBan, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: 0, startMs: 5_000, endMs: 6_000, source: "phase-transition-lock"));

        // 窗口内所有动作种类都不许发起。
        Assert.True(set.IsProhibited(5_500, 1, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.True(set.IsProhibited(5_500, 2, PlanActionKind.Ogcd, PlanTargetId.None));
        Assert.True(set.IsProhibited(5_500, 3, PlanActionKind.Item, PlanTargetId.None));
        Assert.True(set.IsProhibited(5_500, 4, PlanActionKind.Potion, PlanTargetId.None));

        // **等待不被禁**：这是"只能不打"与"不可行"的分界线。
        Assert.False(set.IsProhibited(5_500, 0, PlanActionKind.Wait, PlanTargetId.None));

        // 窗口外一切照旧。
        Assert.False(set.IsProhibited(6_000, 1, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.False(set.IsProhibited(4_999, 1, PlanActionKind.Gcd, PlanTargetId.None));
    }

    /// <summary>
    /// <see cref="PlanConstraintKind.ActionLock"/> 是独立的一格：窗口内**连等待都不许**。
    ///
    /// <para>
    /// 它仍然必须保证存在推进时间的路径——行动锁窗口是有界且已知的，窗口结束本身就是路径。
    /// 这里验证"窗口内全禁、窗口后放行"这个形状，正是那条要求可判定的部分。
    /// </para>
    /// </summary>
    [Fact]
    public void ActionLockAlsoBlocksWaits()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionLock, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: 0, startMs: 5_000, endMs: 6_000, source: "cutscene-lock"));

        Assert.True(set.IsProhibited(5_500, 1, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.True(set.IsProhibited(5_500, 0, PlanActionKind.Wait, PlanTargetId.None));
        // 锁结束之后一切恢复：推进时间的路径存在。
        Assert.False(set.IsProhibited(6_000, 0, PlanActionKind.Wait, PlanTargetId.None));
        Assert.False(set.IsProhibited(6_000, 1, PlanActionKind.Gcd, PlanTargetId.None));
    }

    /// <summary>软禁令只扣分、从不判死，且同样不把等待算成违规。</summary>
    [Fact]
    public void SoftWindowBanScoresButDoesNotProhibitAndSkipsWaits()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.WindowBan, PlanHardness.Soft, PlanConstraintOwnership.Automatic,
            subject: 0, startMs: 5_000, endMs: 6_000, source: "prefer-not-in-window"));

        Assert.False(set.IsProhibited(5_500, 1, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.Equal(1, set.CountSoftProhibitions(5_500, 1, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.Equal(0, set.CountSoftProhibitions(5_500, 0, PlanActionKind.Wait, PlanTargetId.None));
    }

    /// <summary>
    /// **等待的合法性按整段区间判定，"没锁"与"整段无锁"是两件事。**
    ///
    /// <para>
    /// 有界硬 <see cref="PlanConstraintKind.ActionLock"/> 覆盖 <c>[2500, 3000)</c>。
    /// 在 t=0 上发起一次等待：出发时刻完全在锁外（<see cref="PlanConstraintSet.IsProhibited"/>
    /// 回答"没有锁"，这一点也一并断言，说明点查询本身没错、只是不够）。
    /// </para>
    /// <para>
    /// 而这次等待占的是整段 <c>(0, WaitUntilMs]</c>。于是三类落点必须区分开：
    /// </para>
    /// <list type="bullet">
    /// <item><description>等到锁开始那一刻（<c>2500</c>）：**合法**——半开区间恰好相接不相交，
    /// 到那一刻为止什么都没做，锁还没被碰。</description></item>
    /// <item><description>等到锁中间（<c>2600</c>）或跨过锁末尾（<c>4000</c>）：**不合法**——
    /// 那正是"连等待都不许"被绕开的样子。</description></item>
    /// <item><description>从锁结束那一刻（<c>3000</c>）出发：**合法**，与锁的右开端点一致。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void WaitIsJudgedOverItsWholeIntervalNotJustItsStart()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionLock, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: 0, startMs: 2_500, endMs: 3_000, source: "cutscene-lock"));

        // 点查询在出发时刻上是对的：t=0 时确实没有锁。
        Assert.False(set.IsProhibited(0, 0, PlanActionKind.Wait, PlanTargetId.None));

        // 区间查询才回答真正的问题。
        Assert.False(set.IsProhibitedOver(0, 2_500, 0, PlanActionKind.Wait, PlanTargetId.None));
        Assert.True(set.IsProhibitedOver(0, 2_600, 0, PlanActionKind.Wait, PlanTargetId.None));
        Assert.True(set.IsProhibitedOver(0, 4_000, 0, PlanActionKind.Wait, PlanTargetId.None));
        // 从解禁那一刻出发不跨锁：合法（锁的右端是开的）。
        Assert.False(set.IsProhibitedOver(3_000, 4_000, 0, PlanActionKind.Wait, PlanTargetId.None));
        // 空区间与倒序区间不禁止：没有时间被占。
        Assert.False(set.IsProhibitedOver(1_000, 1_000, 0, PlanActionKind.Wait, PlanTargetId.None));

        // 非等待动作不占区间：退化成发起时刻的点查询，语义不能因此放宽。
        Assert.True(set.IsProhibitedOver(2_600, 4_000, 1, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.False(set.IsProhibitedOver(0, 4_000, 1, PlanActionKind.Gcd, PlanTargetId.None));

        // 解禁未知的锁按 [StartMs, +inf) 处理：绝不会因为"不知道何时结束"而被放行。
        var openEnded = new PlanConstraintSet();
        openEnded.Add(PlanConstraint.CreateOpenEnded(
            PlanConstraintKind.ActionLock, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: 0, startMs: 2_500, source: "unknown-release-lock"));
        Assert.True(openEnded.IsProhibitedOver(0, 4_000, 0, PlanActionKind.Wait, PlanTargetId.None));
        Assert.False(openEnded.IsProhibitedOver(0, 2_500, 0, PlanActionKind.Wait, PlanTargetId.None));

        // 软锁与已被紧急策略覆盖的锁都不参与：区间判定与点查询用同一个"硬且未覆盖"口径。
        var soft = new PlanConstraintSet();
        soft.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionLock, PlanHardness.Soft, PlanConstraintOwnership.Automatic,
            subject: 0, startMs: 2_500, endMs: 3_000, source: "prefer-not-locked"));
        Assert.False(soft.IsProhibitedOver(0, 4_000, 0, PlanActionKind.Wait, PlanTargetId.None));
        Assert.Equal(1, soft.CountSoftProhibitions(2_600, 0, PlanActionKind.Wait, PlanTargetId.None));
    }

    /// <summary>
    /// **窗口禁令不参与区间判定**：它是"不许在窗口内**发起**动作"，而等待本来就不受它约束。
    /// 把 <see cref="PlanConstraintKind.WindowBan"/> 也拉进区间判定，会让"这段时间只能不打"变成
    /// 零合法动作，进而把可行局面误判成不可行——契约对此有专门一条。
    /// </summary>
    [Fact]
    public void WindowBanDoesNotProhibitWaitsOverAnInterval()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.WindowBan, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: 0, startMs: 2_500, endMs: 3_000, source: "phase-transition-window"));

        Assert.False(set.IsProhibitedOver(0, 4_000, 0, PlanActionKind.Wait, PlanTargetId.None));
        // 发起动作仍按点查询判：区间起点落在窗口内就是非法。
        Assert.True(set.IsProhibitedOver(2_600, 4_000, 1, PlanActionKind.Gcd, PlanTargetId.None));
    }

    /// <summary>
    /// **"知道禁令、不知道何时解禁"必须可表达**（契约要求 <c>EndMs</c> 允许未知 + 显式标志）。
    ///
    /// <para>
    /// 未知结束时它从 <see cref="PlanConstraint.StartMs"/> 起**一直生效**——
    /// 不会被悄悄当成"已经结束"，也不会被当成"到某个默认视界为止"。
    /// <see cref="PlanConstraint.Covers"/> 在未知窗口上只对未知区间成立（否则无从判断）。
    /// </para>
    /// </summary>
    [Fact]
    public void OpenEndedBanAppliesFromStartUntilKnownRestore()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.CreateOpenEnded(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: 42, startMs: 1_000, source: "player-tethered-unknown-release"));

        var constraint = set.Constraints[0];
        Assert.False(constraint.HasKnownEnd);
        Assert.Equal(PlannerClock.UnknownMs, constraint.EndMs);
        Assert.Equal(1_000, constraint.StartMs);

        // 起点之前不生效。
        Assert.False(set.IsProhibited(999, 42, PlanActionKind.Gcd, PlanTargetId.None));
        // 起点之后一直生效——包括远超任何"合理默认"的时刻。
        Assert.True(set.IsProhibited(1_000, 42, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.True(set.IsProhibited(1_000_000, 42, PlanActionKind.Gcd, PlanTargetId.None));

        // Covers：未知结束不能声称覆盖一个已知终点的区间。
        Assert.False(constraint.Covers(2_000, 9_000));
        Assert.True(constraint.Covers(2_000, PlannerClock.UnknownMs));
        // HasWindow 只在结束已知时才可能有意义。
        Assert.False(constraint.HasWindow);
    }

    /// <summary>已知的定时解禁照常工作：它必须进未来规划，而不是被当成未知一直生效。</summary>
    [Fact]
    public void KnownEndStillExpires()
    {
        var constraint = PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: 42, startMs: 1_000, endMs: 2_000, source: "tethered-until-2s");

        Assert.True(constraint.HasKnownEnd);
        Assert.True(constraint.HasWindow);
        Assert.True(constraint.AppliesAt(1_999));
        Assert.False(constraint.AppliesAt(2_000));
        Assert.True(constraint.Covers(1_200, 1_800));
        Assert.False(constraint.Covers(1_200, 2_200));
    }

    /// <summary>
    /// **冲突绝不静默放宽**：同一主体的硬禁令与硬义务窗口相交 → 必须被检测出来，
    /// 且两边都在结果里（能追到是谁提的）。
    /// </summary>
    [Fact]
    public void ConflictingHardConstraintsAreBothReported()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: 42, startMs: 1_000, endMs: 3_000, source: "timeline-forbids-42"));
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionObligation, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            subject: 42, startMs: 2_000, endMs: 4_000, source: "player-demands-42"));

        var conflicts = new PlanConstraintConflict[PlanCapacity.Constraints];
        var count = set.DetectConflicts(conflicts, out _);

        Assert.Equal(1, count);
        Assert.True(conflicts[0].WindowsOverlap);
        Assert.Equal("timeline-forbids-42", conflicts[0].Left.Source);
        Assert.Equal("player-demands-42", conflicts[0].Right.Source);

        // 冲突必须能直接被折成不可行证据，且证据带双方主体。
        var evidence = PlanInfeasibilityEvidence.FromConflict(conflicts[0]);
        Assert.Equal(PlanInfeasibilityKind.ConstraintConflict, evidence.Kind);
        Assert.True(evidence.HasTwoParties);
        Assert.Equal(PlanConstraintOwnership.ExternalHeld, evidence.Party1.Ownership);
        Assert.Equal(PlanConstraintOwnership.PlayerHeld, evidence.Party2.Ownership);
    }

    /// <summary>窗口不相交的同主体禁令与义务**不是**冲突：它们可以是先后两件事。</summary>
    [Fact]
    public void DisjointBanAndObligationAreNotAConflict()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 42, startMs: 0, endMs: 1_000, source: "ban-early"));
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionObligation, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 42, startMs: 2_000, endMs: 3_000, source: "must-late"));

        var conflicts = new PlanConstraintConflict[PlanCapacity.Constraints];
        Assert.Equal(0, set.DetectConflicts(conflicts, out _));
    }

    /// <summary>一硬一软、同一主体、窗口相交：不构成不可行（软的那条只扣分）。</summary>
    [Fact]
    public void HardAndSoftDoNotConflict()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 42, startMs: 0, endMs: 5_000, source: "ban"));
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionObligation, PlanHardness.Soft, PlanConstraintOwnership.PlayerHeld,
            subject: 42, startMs: 0, endMs: 5_000, source: "prefer"));

        var conflicts = new PlanConstraintConflict[PlanCapacity.Constraints];
        Assert.Equal(0, set.DetectConflicts(conflicts, out _));
    }

    /// <summary>
    /// 紧急策略是**唯一**的覆盖入口，且它必须留下痕迹：置位 <c>EmergencyPolicyApplied</c> 并递增版本。
    /// "放宽了"永远是一个可观测的事实。
    /// </summary>
    [Fact]
    public void EmergencyOverrideIsObservable()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            subject: 42, startMs: 0, endMs: 5_000, source: "player-ban"));

        Assert.False(set.EmergencyPolicyApplied);
        var versionBefore = set.Version;
        // 覆盖前：禁令生效，动作被禁。
        Assert.True(set.IsProhibited(1_000, 42, PlanActionKind.Gcd, PlanTargetId.None));

        set.OverrideWithEmergencyPolicy(0, "boss-dying-burst");

        Assert.True(set.EmergencyPolicyApplied);
        Assert.Equal(versionBefore + 1, set.Version);
        // **真的放宽了**：约束不再禁止那个动作（只置一个布尔而不动约束等于空操作）。
        Assert.False(set.IsProhibited(1_000, 42, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.True(set.IsOverriddenByEmergencyPolicy(0));
        // **来源被记住**：只留一个 bool 的话，"放宽了"在结果里再也追不到出处。
        Assert.Equal("boss-dying-burst", set.EmergencyPolicySource);
    }

    /// <summary>
    /// 被紧急策略覆盖的那条约束**不再参与冲突检测**：它已经不算硬禁令了，
    /// 再拿它和别条算冲突会造出一个"因为放宽而产生的冲突"，那是自相矛盾的。
    /// </summary>
    [Fact]
    public void OverriddenConstraintNoLongerConflicts()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            subject: 42, startMs: 0, endMs: 5_000, source: "player-ban"));
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionObligation, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 42, startMs: 0, endMs: 5_000, source: "must-42"));

        var conflicts = new PlanConstraintConflict[PlanCapacity.Constraints];
        Assert.Equal(1, set.DetectConflicts(conflicts, out _));

        set.OverrideWithEmergencyPolicy(0, "boss-dying-burst");
        Assert.Equal(0, set.DetectConflicts(conflicts, out _));
    }

    /// <summary>外部持有的约束**不许**被覆盖：那是别人给的限制，规划器无权单方面取消。</summary>
    [Fact]
    public void ExternallyHeldConstraintCannotBeOverridden()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.WindowBan, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: 0, startMs: 0, endMs: 5_000, source: "timeline-lock"));

        Assert.Throws<InvalidOperationException>(() => set.OverrideWithEmergencyPolicy(0, "player-wants-burst"));
        Assert.False(set.EmergencyPolicyApplied);
    }

    /// <summary>整批替换让 Epoch +1、Version 归 0：两级版本的分工不能合并。</summary>
    [Fact]
    public void ReplaceAllBumpsEpochAndResetsVersion()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 1, startMs: 0, endMs: 1_000, source: "a"));
        Assert.Equal(1, set.Version);
        Assert.Equal(0, set.Epoch);

        set.ReplaceAll([PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 2, startMs: 0, endMs: 1_000, source: "b")]);

        Assert.Equal(1, set.Epoch);
        Assert.Equal(0, set.Version);
        Assert.Equal(1, set.Count);
    }

    /// <summary>
    /// <see cref="PlanConstraintSet.Supersede"/> 的语义：**只有严格更大的版本**才替换，
    /// 否则返回 <c>false</c> 且集合一字不动；替换是"换掉那一条"，不是"再加一条"。
    ///
    /// <para>
    /// 等价版本这一档是重点：把"严格大于"松成"大于等于"，同版本会被接受，
    /// 于是"把过期的约束写回去"这条路径重新打开，而返回值仍然是 <c>true</c>——
    /// 两者在读数上完全同形。所以这里必须同时钉住返回值、条数、以及**集合里的内容没变**。
    /// </para>
    /// </summary>
    [Fact]
    public void SupersedeOnlyAcceptsStrictlyGreaterVersions()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 42, startMs: 0, endMs: 5_000, source: "v1", version: 1));
        var versionAfterAdd = set.Version;
        var epochAfterAdd = set.Epoch;
        var constraintVersionAfterAdd = set.ConstraintVersion;

        // 同版本：不许替换（松成 >= 的话这一条会变成 true，且窗口被改成 9000）。
        Assert.False(set.Supersede(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 42, startMs: 0, endMs: 9_000, source: "same-version", version: 1)));
        // 更旧版本：不许替换。
        Assert.False(set.Supersede(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 42, startMs: 0, endMs: 9_000, source: "older-version", version: 0)));
        // 主体/种类对不上：不许替换（这条不是"同一条的新版本"）。
        Assert.False(set.Supersede(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 43, startMs: 0, endMs: 9_000, source: "other-subject", version: 9)));

        Assert.Equal(versionAfterAdd, set.Version);
        // 失败路径连 Epoch 都不许动：被拒绝的改写不是"换了一批"。
        Assert.Equal(epochAfterAdd, set.Epoch);
        Assert.Equal(1, set.Count);
        Assert.True(set.TryGetAt(0, out var kept));
        Assert.Equal("v1", kept.Source);
        Assert.Equal(5_000, kept.EndMs);
        Assert.Equal(1, kept.Version);

        // 严格更大：替换那一条，版本 +1，条数不变（不是追加）。
        Assert.True(set.Supersede(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 42, startMs: 0, endMs: 9_000, source: "v2", version: 2)));
        Assert.Equal(versionAfterAdd + 1, set.Version);
        // 改写是"同一批里改了一条"，不是"换了一批"：Epoch 不动，否则缓存会平白失效一整段。
        Assert.Equal(epochAfterAdd, set.Epoch);
        // ConstraintVersion 必须跟着走：它是状态的约束分量，缓存失效全靠它。
        Assert.Equal(constraintVersionAfterAdd + 1, set.ConstraintVersion);
        Assert.Equal(1, set.Count);
        Assert.True(set.TryGetAt(0, out var replaced));
        Assert.Equal("v2", replaced.Source);
        Assert.Equal(9_000, replaced.EndMs);
        Assert.Equal(2, replaced.Version);
    }

    /// <summary>
    /// 被紧急策略覆盖过的那条约束，在**换成新版本**后重新生效：
    /// "放宽"属于旧版本那一件事，不许顺着版本号漂到新版本上。
    /// </summary>
    [Fact]
    public void SupersedeRearmsAnOverriddenConstraint()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            subject: 42, startMs: 0, endMs: 5_000, source: "v1", version: 1));
        set.OverrideWithEmergencyPolicy(0, "boss-dying-burst");
        Assert.True(set.IsOverriddenByEmergencyPolicy(0));
        Assert.False(set.IsProhibited(1_000, 42, PlanActionKind.Gcd, PlanTargetId.None));
        var versionAfterOverride = set.Version;
        var epochAfterOverride = set.Epoch;

        // 同版本的重写**不许**重新武装：否则"把刚放宽的那条再写一遍"就能把覆盖洗掉，
        // 而"其实是同一条"这件事在读数上完全看不出来。严格大于在这里不是细节，是唯一防线。
        Assert.False(set.Supersede(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            subject: 42, startMs: 0, endMs: 5_000, source: "v1-again", version: 1)));
        Assert.True(set.IsOverriddenByEmergencyPolicy(0));
        Assert.False(set.IsProhibited(1_000, 42, PlanActionKind.Gcd, PlanTargetId.None));
        Assert.Equal(versionAfterOverride, set.Version);
        Assert.Equal(epochAfterOverride, set.Epoch);

        Assert.True(set.Supersede(PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            subject: 42, startMs: 0, endMs: 5_000, source: "v2", version: 2)));

        // 新版本重新生效：覆盖标记被清掉，禁令真的又禁了。
        Assert.False(set.IsOverriddenByEmergencyPolicy(0));
        Assert.True(set.IsProhibited(1_000, 42, PlanActionKind.Gcd, PlanTargetId.None));
        // 重新武装只是清标记，不撤销"曾经覆盖过"这个事实：紧急策略的痕迹必须留得住。
        Assert.True(set.EmergencyPolicyApplied);
        Assert.Equal("boss-dying-burst", set.EmergencyPolicySource);
        Assert.Equal(1, set.Count);
        // 一次成功的改写只让集合版本 +1，不动 Epoch。
        Assert.Equal(versionAfterOverride + 1, set.Version);
        Assert.Equal(epochAfterOverride, set.Epoch);
    }

    /// <summary>没有来源的约束不许进集合：它进不了不可行证据，也就无法被追责。</summary>
    [Fact]
    public void ConstraintMustNameItsSource()
    {
        Assert.Throws<ArgumentException>(() => PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 1, startMs: 0, endMs: 1_000, source: "   "));
        Assert.Throws<ArgumentException>(() => PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 1, startMs: 0, endMs: 1_000, source: string.Empty));
    }

    /// <summary>空窗口的约束没有意义，构造时拒绝而不是等到评估时才表现成"从不生效"。</summary>
    [Fact]
    public void ConstraintWindowMustBeNonEmpty()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 1, startMs: 1_000, endMs: 1_000, source: "zero-length"));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            subject: 1, startMs: PlannerClock.UnknownMs, endMs: 1_000, source: "unknown-start"));
    }

    /// <summary>义务与禁令的归类：<c>IsObligation</c> / <c>IsProhibition</c> 必须互斥且覆盖契约的全部种类。</summary>
    [Fact]
    public void ConstraintClassificationIsExhaustive()
    {
        var obligations = new[]
        {
            PlanConstraintKind.ActionObligation,
            PlanConstraintKind.EffectObligation,
            PlanConstraintKind.TriggerRequirement,
            // 契约原文的九种里没有它，但没有它"含目标"这条退出条件拿不出不被点名逼出来的证据：
            // `ActionObligation` 按定义要点名动作 id，而点名 id 违反 §10.2。
            PlanConstraintKind.TargetObligation
        };
        var prohibitions = new[]
        {
            PlanConstraintKind.ActionBan,
            PlanConstraintKind.CategoryBan,
            PlanConstraintKind.WindowBan,
            PlanConstraintKind.TargetBan,
            // 行动锁是"不许做"的一族，但它禁的是**连等待**，与 WindowBan 不是同一格。
            PlanConstraintKind.ActionLock
        };

        foreach (var kind in obligations)
        {
            var constraint = PlanConstraint.Create(kind, PlanHardness.Hard, PlanConstraintOwnership.Automatic, 1, 0, 1_000, "s");
            Assert.True(constraint.IsObligation);
            Assert.False(constraint.IsProhibition);
        }

        foreach (var kind in prohibitions)
        {
            var constraint = PlanConstraint.Create(kind, PlanHardness.Hard, PlanConstraintOwnership.Automatic, 1, 0, 1_000, "s");
            Assert.True(constraint.IsProhibition);
            Assert.False(constraint.IsObligation);
        }

        // RiskBudget 不属于两者，所以单独确认它两边都不是。
        var risk = PlanConstraint.Create(PlanConstraintKind.RiskBudget, PlanHardness.Hard, PlanConstraintOwnership.Automatic, 0, 0, 1_000, "s");
        Assert.False(risk.IsObligation);
        Assert.False(risk.IsProhibition);

        // **十种，且每一种都被三个判定中的恰好一个认领。** 硬编码数字是为了让"新加了一格
        // 但没归类"这件事在编译期之后立刻变红——`PlanConstraintKinds` 的三分类必须完整。
        Assert.Equal(10, Enum.GetValues<PlanConstraintKind>().Length);
        foreach (var kind in Enum.GetValues<PlanConstraintKind>())
        {
            var claims = new[]
            {
                kind.IsObligationKind(),
                kind.IsProhibitionKind(),
                kind.IsNeitherKind()
            };
            Assert.Equal(1, claims.Count(claimed => claimed));
        }
    }

    /// <summary>
    /// **冲突检测不能静默截断**（契约明令：检测结果超过输出容量时必须能看出来被截断）。
    ///
    /// <para>
    /// 造 5 对冲突（同一主体、硬禁令 vs 硬义务、窗口相交），只给 2 格缓冲：
    /// 必然写不下，此时 <c>truncated</c> 必须为真。"写不下"与"没有更多"必须不同形。
    /// </para>
    /// </summary>
    [Fact]
    public void ConflictDetectionReportsTruncation()
    {
        var set = new PlanConstraintSet();
        for (var index = 1; index <= 5; index++)
        {
            set.Add(PlanConstraint.Create(
                PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
                subject: index, startMs: 0, endMs: 10_000, source: $"ban-{index}"));
            set.Add(PlanConstraint.Create(
                PlanConstraintKind.ActionObligation, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
                subject: index, startMs: 0, endMs: 10_000, source: $"must-{index}"));
        }

        var tooSmall = new PlanConstraintConflict[2];
        var written = set.DetectConflicts(tooSmall, out var truncated);
        Assert.Equal(2, written);
        Assert.True(truncated);

        // 缓冲够大时不报截断，且五对都在。
        var big = new PlanConstraintConflict[PlanCapacity.Constraints];
        var all = set.DetectConflicts(big, out var truncatedAll);
        Assert.Equal(5, all);
        Assert.False(truncatedAll);
    }

    /// <summary>
    /// **类别禁令对动作义务的重叠也要报出来**：两者 <c>Subject</c> 数值不相等
    /// （前者是 <see cref="PlanActionKind"/>，后者是动作 id），只比 <c>Subject</c> 会漏掉这类矛盾。
    ///
    /// <para>
    /// 类别与动作之间的映射由调用方提供（内核不持有动作表），所以这里传一个显式查表器。
    /// 不提供时不比较——这条边界在 <see cref="PlanConstraintSet.DetectConflicts"/> 的文档里写明。
    /// </para>
    /// </summary>
    [Fact]
    public void CategoryBanOverlappingActionObligationIsDetected()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.CategoryBan, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: (int)PlanActionKind.Gcd, startMs: 0, endMs: 5_000, source: "no-gcd-in-window"));
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionObligation, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            subject: 100, startMs: 1_000, endMs: 2_000, source: "must-hit-100"));

        var conflicts = new PlanConstraintConflict[PlanCapacity.Constraints];
        var count = set.DetectConflicts(conflicts, out var truncated, id => id == 100 ? PlanActionKind.Gcd : null);

        Assert.False(truncated);
        Assert.Equal(1, count);
        Assert.Equal(PlanConstraintKind.CategoryBan, conflicts[0].Left.Kind);
        Assert.True(conflicts[0].WindowsOverlap);
    }

    /// <summary>
    /// **能力边界要精确**：不提供动作种类查表器时，类别对动作的重叠**不被检测**。
    /// 这条断言把"欠检"从可能的 bug 变成写明的行为——契约允许欠检，只要求说清楚。
    /// </summary>
    [Fact]
    public void CategoryOverlapIsNotDetectedWithoutAKindResolver()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.CategoryBan, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: (int)PlanActionKind.Gcd, startMs: 0, endMs: 5_000, source: "no-gcd-in-window"));
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionObligation, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            subject: 100, startMs: 1_000, endMs: 2_000, source: "must-hit-100"));

        var conflicts = new PlanConstraintConflict[PlanCapacity.Constraints];
        Assert.Equal(0, set.DetectConflicts(conflicts, out _));
    }

    /// <summary>查表器返回 null（"这个 id 不认识"）时也不猜：不报冲突，而不是拿默认种类凑一个。</summary>
    [Fact]
    public void UnknownActionKindDoesNotCreateAFalseConflict()
    {
        var set = new PlanConstraintSet();
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.CategoryBan, PlanHardness.Hard, PlanConstraintOwnership.ExternalHeld,
            subject: (int)PlanActionKind.Gcd, startMs: 0, endMs: 5_000, source: "no-gcd-in-window"));
        set.Add(PlanConstraint.Create(
            PlanConstraintKind.ActionObligation, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            subject: 100, startMs: 1_000, endMs: 2_000, source: "must-hit-100"));

        var conflicts = new PlanConstraintConflict[PlanCapacity.Constraints];
        Assert.Equal(0, set.DetectConflicts(conflicts, out _, _ => null));
    }
    /// <summary>
    /// **内容没变的 `ReplaceAll` 不得推进版本**（P2 阶段评审 N3 的回归网）。
    ///
    /// <para>
    /// `BardResolver.Refresh` **每帧**都调 `ReplaceAll([])` 重新贡献约束。
    /// 无条件 `Epoch++` 让 `ConstraintVersion = Epoch * 1e6 + Version` 每帧跳 1 000 000，
    /// 实测逐帧读数 `v1=1000002 v2=2000003 v3=3000003`——内容完全不变。
    /// </para>
    /// <para>
    /// 后果：`CanReusePlanWith` 的跨帧比较**永远为假**，"复用上一次的方案"在接上生产之后
    /// 退化成"每帧重规划"。今天 `PlanRecheck` 零调用点所以无行为后果，
    /// 但它是"接上的第一天就会炸"的那类陷阱。
    /// </para>
    /// <para>
    /// 判据两侧都要：**同一批约束重复喂** ⇒ 版本不动、`CanReusePlanWith` 为真；
    /// **换一条约束** ⇒ 版本必须动、`CanReusePlanWith` 为假。只测一侧的实现可以永远返回常量。
    /// </para>
    /// </summary>
    [Fact]
    public void ReplaceAllWithIdenticalContentDoesNotBumpTheVersion()
    {
        var set = new PlanConstraintSet();
        var constraint = PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
            97, 0, 30_000, "测试：禁重射");

        var batch = new[] { constraint };
        set.ReplaceAll(batch);
        var afterFirst = set.ConstraintVersion;

        // 同样的内容再喂两遍：版本必须不动。
        set.ReplaceAll(batch);
        set.ReplaceAll(batch);
        Assert.Equal(afterFirst, set.ConstraintVersion);

        // 而 `CanReusePlanWith` 必须因此为**真**（同一份约束 ⇒ 方案可复用）。
        var versions = PlanStateVersions.Initial.WithConstraints(set);
        Assert.True(versions.CanReusePlanWith(PlanStateVersions.Initial.WithConstraints(set)));

        // 换一条约束：版本必须动，且 `CanReusePlanWith` 转假。
        var different = new[]
        {
            PlanConstraint.Create(
                PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.Automatic,
                98, 0, 30_000, "测试：禁另一条")
        };
        set.ReplaceAll(different);
        Assert.NotEqual(afterFirst, set.ConstraintVersion);
        Assert.False(versions.CanReusePlanWith(PlanStateVersions.Initial.WithConstraints(set)));
    }}
