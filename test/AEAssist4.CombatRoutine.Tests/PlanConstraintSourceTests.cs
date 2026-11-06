using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// **约束生产路径**：玩家控制 → 带绝对窗口的 <see cref="PlanConstraint"/>。
///
/// <para>
/// P0/P1 冻结了约束的形状，但全仓 <c>new PlanConstraintSet()</c> 都在测试里，生产代码里
/// 一个构造点都没有。后果不是"少一个便利方法"，而是三件真事：
/// </para>
/// <list type="bullet">
/// <item><description><c>Ownership</c> 三分没有读者，于是"玩家的意图能不能被让步"无从判定；</description></item>
/// <item><description><c>ConstraintVersion</c> 永远不会因为玩家按热键而变化，
/// 于是缓存不会失效、规划器会拿旧方案继续执行；</description></item>
/// <item><description>"禁了爆发"这件事在规划器眼里**不存在**，只有包自己的候选门看得见——
/// 那正是计划 §9.3「所有自动路径统一复检」要消除的形状。</description></item>
/// </list>
/// <para>
/// 这一组测试守的是那条链的每一段。判据一律是"约束集里现在有什么"这种可数的东西，
/// 不是"控制层的布尔对不对"——后者在 P1 之前就已经是对的。
/// </para>
/// </summary>
public sealed class PlanConstraintSourceTests
{
    private const long SuppressMs = 4_000;

    /// <summary>
    /// 按一次"临时关爆发"4 秒 → 约束集里出现**带绝对窗口**的禁令，起点是按下那一刻。
    ///
    /// <para>
    /// 手算：在 t = 10 000 按 4 秒 ⇒ 窗口 <c>[10 000, 14 000)</c>，每条禁令的
    /// <c>StartMs</c>/<c>EndMs</c>/<c>Source</c> 都必须写实。旧实现只有"剩余 4 000 毫秒"这个数，
    /// 起点信息根本不存在——所以"窗口起点"这一格在旧代码上**无法**通过。
    /// </para>
    /// </summary>
    [Fact]
    public void SuppressionBecomesAConstraintWithAbsoluteWindow()
    {
        var control = new BardControl();
        control.Advance(10_000);
        control.SuppressBurst(SuppressMs, 10_000);

        var set = new PlanConstraintSet();
        var source = new BardConstraintSource(control);
        var written = source.Contribute(10_000, set, out var full);

        Assert.True(written > 0, "a suppression must produce at least one constraint");
        Assert.Equal(0, full);
        Assert.Equal(written, set.Count);

        foreach (var constraint in set.Constraints)
        {
            Assert.Equal(PlanConstraintKind.ActionBan, constraint.Kind);
            Assert.Equal(PlanHardness.Hard, constraint.Hardness);
            Assert.Equal(PlanConstraintOwnership.PlayerHeld, constraint.Ownership);
            // **绝对窗口**：按下那一刻起算，不是"从现在起还剩多久"。
            Assert.Equal(10_000, constraint.StartMs);
            Assert.Equal(14_000, constraint.EndMs);
            Assert.True(constraint.HasKnownEnd);
            Assert.False(string.IsNullOrWhiteSpace(constraint.Source));
        }

        // 窗口生效期内确实禁住了那些动作，窗口之外不禁。
        var banned = set.Constraints[0].Subject;
        Assert.True(set.IsProhibited(10_000, banned, PlanActionKind.Ogcd, PlanTargetId.None));
        Assert.True(set.IsProhibited(13_999, banned, PlanActionKind.Ogcd, PlanTargetId.None));
        Assert.False(set.IsProhibited(14_000, banned, PlanActionKind.Ogcd, PlanTargetId.None));
    }

    /// <summary>
    /// **窗口起点是"按下那一刻"，不是"生成约束那一刻"。**
    ///
    /// <para>
    /// 这两者只在"按下之后隔了几帧才生成约束"时才分得开，而那正是生产里的常态：
    /// 热键回调写 <see cref="BardControl"/>，约束由 resolver 在下一帧（甚至更晚）才收集。
    /// 若用"收集时刻"当起点，窗口会被整体后移——玩家按了 4 秒，实际只禁了
    /// <c>4 000 − 延迟</c> 毫秒，而所有读数看上去都合理。
    /// </para>
    /// <para>
    /// 手算：t = 10 000 按下 4 秒、t = 10 500 才生成约束 ⇒ 窗口仍是 <c>[10 000, 14 000)</c>，
    /// 而不是 <c>[10 500, 14 500)</c>。
    /// </para>
    /// </summary>
    [Fact]
    public void WindowStartIsThePressInstantNotTheCollectionInstant()
    {
        var control = new BardControl();
        control.Advance(10_000);
        control.SuppressBurst(SuppressMs, 10_000);

        // 过了 500 ms 才收集（生产里就是一帧或多帧之后）。
        control.Advance(10_500);
        var set = new PlanConstraintSet();
        new BardConstraintSource(control).Contribute(10_500, set, out _);

        Assert.True(set.Count > 0);
        foreach (var constraint in set.Constraints)
        {
            Assert.Equal(10_000, constraint.StartMs);
            Assert.Equal(14_000, constraint.EndMs);
        }

        // 于是这段时间确实禁住了；若是按收集时刻起算，10 200 会落在窗口外而被放行。
        var banned = set.Constraints[0].Subject;
        Assert.True(set.IsProhibited(10_200, banned, PlanActionKind.Ogcd, PlanTargetId.None));
    }

    /// <summary>
    /// **定时抑制到期后，约束版本必须前进**——否则缓存拿着旧键复用一个按旧约束算出来的方案。
    ///
    /// <para>
    /// 手算：t = 0 按 4 秒 ⇒ 版本 V1；t = 4 000 到期，<see cref="PlanConstraintSet.RemoveExpired"/>
    /// 删掉那几条 ⇒ 版本必须变。旧实现里到期只是把 <c>int</c> 归零，版本不动。
    /// </para>
    /// </summary>
    [Fact]
    public void TimedRecoveryBumpsTheConstraintVersion()
    {
        var control = new BardControl();
        control.Advance(0);
        control.SuppressBurst(SuppressMs, 0);

        var set = new PlanConstraintSet();
        var source = new BardConstraintSource(control);
        source.Contribute(0, set, out _);

        var versionWhileSuppressed = set.ConstraintVersion;
        Assert.True(set.Count > 0);

        // 推进到抑制结束之后，把过期的清掉。
        control.Advance(4_000);
        Assert.False(control.BurstBlocked, "the suppression must lapse once its absolute window passes");

        var removed = set.RemoveExpired(4_000);
        Assert.True(removed > 0, "expired constraints must be removable");
        Assert.NotEqual(versionWhileSuppressed, set.ConstraintVersion);

        // 版本前进之后，缓存判定必须转假。
        var versions = new PlanStateVersions();
        var before = versions.WithConstraints(new PlanConstraintSet());
        Assert.False(before.CanReusePlanWith(versions.WithConstraints(set)));
    }

    /// <summary>
    /// **时间倒退不得让已到期的抑制复活**。光把"剩余毫秒"换成"绝对时刻"**不够**。
    ///
    /// <para>
    /// 场景：t = 0 按 4 秒 → t = 5 000（已过期，不再生效）→ 时间倒退到 t = 1 000。
    /// 剩余量版本在倒退时"只重新锚定、不扣减"，抑制重新变成"还剩 4 000 毫秒"；
    /// 而绝对时刻版本会让 <c>4 000 &gt; 1 000</c> 重新成立——**两版都会复活**。
    /// 所以"倒退"这件事本身必须被识别成"换了一条时间轴"，并把全部绝对时刻作废。
    /// </para>
    /// <para>
    /// 判据不只落在布尔上：约束集里也不能再出现那几条。
    /// </para>
    /// </summary>
    [Fact]
    public void RewindingTimeDoesNotResurrectASuppression()
    {
        var control = new BardControl();
        control.Advance(0);
        control.SuppressBurst(SuppressMs, 0);
        Assert.True(control.BurstBlocked);

        control.Advance(5_000);
        Assert.False(control.BurstBlocked, "the window has passed");

        // 时间倒退（换场/暂停/重载）。
        control.Advance(1_000);
        Assert.False(control.BurstBlocked, "rewinding must not revive a lapsed suppression");
        Assert.Equal(PlannerClock.UnknownMs, control.BurstSuppressUntilMs);

        // 而且它也不会产生约束。
        var set = new PlanConstraintSet();
        new BardConstraintSource(control).Contribute(1_000, set, out _);
        Assert.Equal(0, set.Count);
    }

    /// <summary>
    /// **设置开关是"结束时刻未知"，不是"到视界为止"。** 两者在不可行证据里是不同的事实。
    ///
    /// <para>
    /// 手算：把设置里的"关爆发"打开、不按热键 ⇒ 约束的 <c>HasKnownEnd</c> 为假、
    /// <c>EndMs</c> 是 <see cref="PlannerClock.UnknownMs"/>，且 <c>AppliesAt</c> 对未来任意时刻都为真。
    /// 编一个结束时刻（哪怕很远的视界）会把一条仍然生效的禁令在某一点悄悄放掉。
    /// </para>
    /// </summary>
    [Fact]
    public void SettingsToggleProducesAnOpenEndedConstraint()
    {
        var control = new BardControl();
        control.ApplySettings(burstDisabled: true, dotDisabled: false, banned: 0);
        control.Advance(0);

        var set = new PlanConstraintSet();
        var written = new BardConstraintSource(control).Contribute(0, set, out var full);

        Assert.True(written > 0);
        Assert.Equal(0, full);
        foreach (var constraint in set.Constraints)
        {
            Assert.False(constraint.HasKnownEnd, "a settings toggle has no known release instant");
            Assert.Equal(PlannerClock.UnknownMs, constraint.EndMs);
            Assert.True(constraint.AppliesAt(0));
            // 未来任意时刻都仍然生效。
            Assert.True(constraint.AppliesAt(10 * 60_000));
        }
    }

    /// <summary>
    /// **约束的 Subject 是机制侧动作 id，不是包内的枚举序号。**
    ///
    /// <para>
    /// 两者不是同一个数：<see cref="BardAction"/> 是数组下标，事实表里的是游戏动作 id。
    /// 把序号当 id 写进约束，禁令会指向一个**不存在的动作**，于是"玩家禁了猛者"
    /// 在规划器里一条都不生效，而所有断言仍然是绿的。
    /// </para>
    /// <para>
    /// 判据用具体数值：猛者强击的机制侧 id 是 101。这条测试在"写序号"的实现上会红
    /// （除非序号巧合等于 101，而它不是）。
    /// </para>
    /// </summary>
    [Fact]
    public void ConstraintSubjectIsTheMechanismActionIdNotTheEnumOrdinal()
    {
        var control = new BardControl();
        control.ApplySettings(burstDisabled: true, dotDisabled: false, banned: 0);
        control.Advance(0);

        var set = new PlanConstraintSet();
        new BardConstraintSource(control).Contribute(0, set, out _);

        var subjects = new HashSet<int>();
        foreach (var constraint in set.Constraints)
            subjects.Add(constraint.Subject);

        // 猛者强击（101）/ 战斗之声（118）/ 光明神的最终乐章（25785）都是爆发类。
        Assert.Contains(101, subjects);
        Assert.Contains(118, subjects);
        Assert.Contains(25785, subjects);

        // 而"包内枚举序号"里 0/1/2 这些绝不能出现（它们不是任何诗人的动作 id）。
        // 这条是反方向的护栏：写序号的实现会在这里同时撞上两条。
        Assert.DoesNotContain(0, subjects);
        Assert.DoesNotContain(1, subjects);
        Assert.DoesNotContain(2, subjects);
    }

    /// <summary>
    /// **禁止名单里的单个动作也进约束，且保底填充不进。**
    ///
    /// <para>
    /// 保底填充（爆发射击）被排除的理由与 <see cref="BardControl.IsBlockedBy"/> 同一条：
    /// 禁掉它等于让 GCD lane 没有候选，整场不出手。规划器侧必须用同一份下界，
    /// 否则"玩家禁了所有动作"在规划器里会变成"什么都不许做"的空域，
    /// 而那与"正常战斗"在状态上同形。
    /// </para>
    /// </summary>
    [Fact]
    public void BannedListEntersTheConstraintSetButTheFillerDoesNot()
    {
        var control = new BardControl();
        var banned = 1UL << (int)BardAction.RagingStrikes;
        banned |= 1UL << (int)BardAction.BurstShot;
        control.ApplySettings(burstDisabled: false, dotDisabled: false, banned: banned);
        control.Advance(0);

        var set = new PlanConstraintSet();
        var written = new BardConstraintSource(control).Contribute(0, set, out _);
        Assert.Equal(1, written);

        var subjects = new HashSet<int>();
        foreach (var constraint in set.Constraints)
            subjects.Add(constraint.Subject);

        Assert.Contains(101, subjects);                                  // 猛者强击真的进去了
        Assert.DoesNotContain((int)BardActions.Of(BardAction.BurstShot).CanonicalId, subjects);
    }

    /// <summary>
    /// **约束集满了不抛，且"没加进去"可观测。**
    ///
    /// <para>
    /// 容量是 <see cref="PlanCapacity.Constraints"/>。P2 起约束会在帧内被生产者填，
    /// 在帧内抛异常等于把战斗停下。判据：第 33 条
    /// **要么**加进去（有已过期的可淘汰）、**要么**返回 <see cref="PlanConstraintAddResult.FullWithNoEvictable"/>，
    /// 但不许抛。
    /// </para>
    /// </summary>
    [Fact]
    public void FullSetReportsAGapInsteadOfThrowing()
    {
        var set = new PlanConstraintSet();
        var nowMs = 1_000L;

        // 填满：全部是"仍在生效且结束未知"的约束，于是没有可淘汰的。
        for (var index = 0; index < PlanCapacity.Constraints; index++)
        {
            var constraint = PlanConstraint.CreateOpenEnded(
                PlanConstraintKind.ActionBan,
                PlanHardness.Hard,
                PlanConstraintOwnership.PlayerHeld,
                100 + index,
                nowMs,
                "test fill");
            Assert.Equal(PlanConstraintAddResult.Added, set.TryAdd(constraint, nowMs));
        }

        Assert.Equal(PlanCapacity.Constraints, set.Count);

        // 第 N+1 条：**不抛**，报缺口。
        var overflow = PlanConstraint.CreateOpenEnded(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            999, nowMs, "test overflow");
        Assert.Equal(PlanConstraintAddResult.FullWithNoEvictable, set.TryAdd(overflow, nowMs));
        Assert.Equal(PlanCapacity.Constraints, set.Count);

        // 换成"有一条已过期"的情形：这一次能加进去，且原因被报出来。
        var withExpired = new PlanConstraintSet();
        var expired = PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            50, 0, 100, "test expired");
        withExpired.TryAdd(expired, 0);
        for (var index = 1; index < PlanCapacity.Constraints; index++)
        {
            withExpired.TryAdd(PlanConstraint.CreateOpenEnded(
                PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
                100 + index, nowMs, "test fill"), nowMs);
        }

        Assert.Equal(PlanCapacity.Constraints, withExpired.Count);
        Assert.Equal(PlanConstraintAddResult.EvictedExpired, withExpired.TryAdd(overflow, nowMs));
        Assert.Equal(PlanCapacity.Constraints, withExpired.Count);
    }

    /// <summary>
    /// **已过期 ≠ 未到期：淘汰只许淘汰前者。**
    ///
    /// <para>
    /// 淘汰一条还没到期的硬约束等于悄悄放宽它——契约禁止静默放宽。
    /// 判据：全部是未到期的约束时，第 N+1 条**必须**被拒（不是被挤掉某一条）。
    /// </para>
    /// </summary>
    [Fact]
    public void EvictionNeverDiscardsAStillActiveConstraint()
    {
        var set = new PlanConstraintSet();
        var nowMs = 1_000L;

        // 填满：每条的窗口都还在未来（EndMs 远大于 nowMs）。
        for (var index = 0; index < PlanCapacity.Constraints; index++)
        {
            set.TryAdd(PlanConstraint.Create(
                PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
                100 + index, nowMs, 1_000_000, "test active"), nowMs);
        }

        var probe = PlanConstraint.Create(
            PlanConstraintKind.ActionBan, PlanHardness.Hard, PlanConstraintOwnership.PlayerHeld,
            999, nowMs, 1_000_000, "test probe");
        Assert.Equal(PlanConstraintAddResult.FullWithNoEvictable, set.TryAdd(probe, nowMs));

        // 一条都没被挤掉：33 条里 32 条仍然是原来那些 Subject。
        var subjects = new HashSet<int>();
        foreach (var constraint in set.Constraints)
            subjects.Add(constraint.Subject);
        Assert.Equal(PlanCapacity.Constraints, subjects.Count);
        Assert.DoesNotContain(999, subjects);
    }

    /// <summary>
    /// **玩家按住的意图：不被规划器自选，但冲突照样算证据。**
    ///
    /// <para>
    /// 这两件事必须分开（见 <see cref="PlanOwnershipGate"/>）：把它压成一个
    /// "要不要忽略这条约束"的布尔，会让"不该选"与"不算数"两种完全不同的情形同形。
    /// </para>
    /// </summary>
    [Fact]
    public void PlayerHeldActionsAreNotSelfSelectedButStillFeasibilityRelevant()
    {
        Assert.False(PlanOwnershipGate.IsSelfSelectable(PlanConstraintOwnership.PlayerHeld));
        Assert.True(PlanOwnershipGate.CountsAsInfeasibilityEvidence(PlanConstraintOwnership.PlayerHeld));
        Assert.True(PlanOwnershipGate.IsOverridableByEmergencyPolicy(PlanConstraintOwnership.PlayerHeld));

        // 规划器自己推的：可以自选。
        Assert.True(PlanOwnershipGate.IsSelfSelectable(PlanConstraintOwnership.Automatic));
        Assert.True(PlanOwnershipGate.CountsAsInfeasibilityEvidence(PlanConstraintOwnership.Automatic));

        // 外部给的：不自选、算证据、**不许**被紧急策略覆盖。
        Assert.False(PlanOwnershipGate.IsSelfSelectable(PlanConstraintOwnership.ExternalHeld));
        Assert.True(PlanOwnershipGate.CountsAsInfeasibilityEvidence(PlanConstraintOwnership.ExternalHeld));
        Assert.False(PlanOwnershipGate.IsOverridableByEmergencyPolicy(PlanConstraintOwnership.ExternalHeld));
    }

    /// <summary>
    /// **内容不变的每帧重建不得推进约束版本**。
    ///
    /// <para>
    /// 写成「先 <c>ReplaceAll([])</c> 再加回来」时，集合在那一瞬间真的是空的，
    /// <c>ReplaceAll</c> 的内容比较看到"非空 → 空 → 非空"的变化，于是版本每帧跳一级。
    /// 任何按版本判"能不能复用上一份方案"的消费者都会退化成每帧重规划。
    /// </para>
    /// <para>
    /// 判据是**跨 100 帧读数恒定**：不是"少跳几次"，是一个都不许跳。
    /// </para>
    /// </summary>
    [Fact]
    public void RebuildingTheSameConstraintsOneHundredTimesDoesNotMoveTheVersion()
    {
        var control = new BardControl();
        control.Advance(0);
        control.SuppressBurst(SuppressMs, 0);

        var set = new PlanConstraintSet();
        var scratch = new PlanConstraintSet();
        var source = new BardConstraintSource(control);
        source.ContributeMerged(0, set, scratch, out _);
        var baseline = set.ConstraintVersion;
        var count = set.Count;
        Assert.True(count > 0);

        // 100 帧，每帧走生产的同一条重建路径。抑制窗口是绝对时刻，所以内容真的一模不变。
        for (var frame = 1; frame <= 100; frame++)
        {
            source.ContributeMerged(0, set, scratch, out var full);
            Assert.Equal(0, full);
            Assert.Equal(baseline, set.ConstraintVersion);
        }

        Assert.Equal(count, set.Count);
    }

    /// <summary>
    /// **别人的约束不许被当成自己的清掉**（§5.5 第四条的现实后果）。
    ///
    /// <para>
    /// 同一帧里有第二个生产者（时间轴窗口、义务）时，重建之后它的每条都必须还在原位。
    /// 按前缀清理的实现在这里会整批丢掉，而且丢得无声。
    /// </para>
    /// </summary>
    [Fact]
    public void ForeignConstraintsSurviveTheRebuild()
    {
        var control = new BardControl();
        control.Advance(0);
        control.SuppressBurst(SuppressMs, 0);
        var source = new BardConstraintSource(control);

        var foreign = PlanConstraint.Create(
            PlanConstraintKind.ActionBan,
            PlanHardness.Hard,
            PlanConstraintOwnership.ExternalHeld,
            777,
            0,
            long.MaxValue,
            "ai.bard: timeline window (planner constraint)");

        var set = new PlanConstraintSet();
        var scratch = new PlanConstraintSet();
        set.TryAdd(foreign, 0);
        var foreignVersionBefore = set.ConstraintVersion;

        // 第一帧重建：别人的那条留下，自己的那批加上。
        source.ContributeMerged(0, set, scratch, out _);
        Assert.Contains(set.Constraints.ToArray(), c => c.Subject == 777 && c.Source == foreign.Source);

        // 再跑一帧：仍然在，且版本因为内容不变而不动。
        var versionAfterFirst = set.ConstraintVersion;
        source.ContributeMerged(0, set, scratch, out _);
        Assert.Contains(set.Constraints.ToArray(), c => c.Subject == 777);
        Assert.Equal(versionAfterFirst, set.ConstraintVersion);
        Assert.NotEqual(foreignVersionBefore, versionAfterFirst);
    }

    /// <summary>
    /// **归属判据按精确来源，不按 `ai.bard:` 前缀**（计划 §5.5 第四条）。
    ///
    /// <para>
    /// 前缀属于整个包，不属于某一个生产者。原来按前缀清理，于是同一前缀下的
    /// 时间轴窗口、义务这类**别的**生产者在下一帧就被当成"自己人"抹掉，
    /// 而"被抹掉"没有任何读数可见。
    /// </para>
    /// </summary>
    [Fact]
    public void OwnershipIsPerSourceAndNotByPackagePrefix()
    {
        var control = new BardControl();
        control.Advance(0);
        var source = new BardConstraintSource(control);

        // 本生产者自己的四个来源串（控制面各档）都算自己的。
        Assert.True(source.Owns(source.SourceName));
        Assert.True(source.Owns("ai.bard: burst suppression (planner constraint)"));
        Assert.True(source.Owns("ai.bard: dot suppression (planner constraint)"));
        Assert.True(source.Owns("ai.bard: banned action (planner constraint)"));

        // 同前缀但不同来源：**不是**自己的，不许被清理。
        Assert.False(source.Owns("ai.bard: timeline window (planner constraint)"));
        Assert.False(source.Owns("ai.bard: obligation (planner constraint)"));
        Assert.False(source.Owns("ai.bard."));
        Assert.False(source.Owns("ai.bard:"));
        Assert.False(source.Owns(null));
        Assert.False(source.Owns(string.Empty));
    }
}

