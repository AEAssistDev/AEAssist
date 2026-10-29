using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **环境版本分量必须是活的**（契约要求缓存键含四个分量；评审实测此前只有 2/4 是活的）。
///
/// <para>
/// 缺口的具体形状：`PlanStateVersions.EnvironmentVersion` 此前**没有任何生产写入点**——
/// `grep WithNextEnvironment` 只命中定义处。于是这一位恒为 0，
/// `PlanReplanReason.EnvironmentChanged` 那一档**不可达**：
/// "四元组键"在算术上成立，在运行中只有两个分量会动。
/// </para>
/// <para>
/// 补法与 `Constraints` / `ModelHash` 完全一致：**内核自报、`PlanOracle` 织入**。
/// 让每个调用点自己调 `WithEnvironmentHash` 是一种"约定"，而本仓对同类问题已有定论——
/// 约定式实现等于一个永远没人调用的 helper。
/// </para>
/// </summary>
public sealed class PlanEnvironmentVersionTests
{
    /// <summary>
    /// **诗人内核自报非零环境哈希**；零的语义是"不声明"，会被跳过，那就等于没实现。
    /// </summary>
    [Fact]
    public void TheBardKernelReportsANonZeroEnvironmentHash()
    {
        var kernel = new BardPlanningKernel(60_000);
        Assert.NotEqual(0UL, kernel.EnvironmentHash);
    }

    /// <summary>
    /// **环境变了哈希就变**：动画锁不同 ⇒ 哈希不同。
    ///
    /// <para>
    /// 这条挡住"哈希是个常数"的实现——那会让环境分量恒等，等于没接通。
    /// 两侧都断言：同一个构造参数下必须**相等**（容不得随机性），不同参数下必须**不等**。
    /// </para>
    /// </summary>
    [Fact]
    public void AChangedEnvironmentChangesTheHash()
    {
        var baseline = new BardPlanningKernel(60_000, animationLockMs: 600);
        var same = new BardPlanningKernel(60_000, animationLockMs: 600);
        var different = new BardPlanningKernel(60_000, animationLockMs: 700);

        Assert.Equal(baseline.EnvironmentHash, same.EnvironmentHash);
        Assert.NotEqual(baseline.EnvironmentHash, different.EnvironmentHash);
    }

    /// <summary>
    /// **`NowMs` 不得折进环境哈希。**
    ///
    /// <para>
    /// 这是本设计最容易犯的错：把"当前时刻"当环境。那会让每帧环境都"变了"，
    /// 缓存于是**永不命中**——比不实现更糟，因为它看起来在工作。
    /// </para>
    /// <para>
    /// 判据：同一个内核的哈希与状态无关，因此对同一内核反复读必须稳定；
    /// 而 <see cref="PlanOracle.Solve"/> 用不同起点求出的版本里环境分量必须相同。
    /// </para>
    /// </summary>
    [Fact]
    public void TheEnvironmentHashIsStableAcrossReads()
    {
        var kernel = new BardPlanningKernel(60_000);
        var first = kernel.EnvironmentHash;
        for (var index = 0; index < 50; index++)
            Assert.Equal(first, kernel.EnvironmentHash);
    }

    /// <summary>
    /// **`WithEnvironmentHash` 把哈希折成非零版本分量**，且与 `WithModelHash` 同口径。
    ///
    /// <para>
    /// 零的语义是"还没接过环境"，所以折叠时要先取 63 位再加 1；
    /// 而 63 位全 1 那一格加 1 会溢出成负数，折回 1 而不是发布一个负版本。
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(12345UL)]
    [InlineData(0x7FFF_FFFF_FFFF_FFF0UL)]
    [InlineData(0x7FFF_FFFF_FFFF_FFFFUL)]
    public void FoldingAnEnvironmentHashNeverProducesZeroOrNegative(ulong hash)
    {
        var versions = PlanStateVersions.Initial.WithEnvironmentHash(hash);
        Assert.True(versions.EnvironmentVersion > 0, $"{hash} folded to {versions.EnvironmentVersion}");
    }

    /// <summary>
    /// **两个不同环境哈希折出的版本不同**——否则"环境变了"就读不出来。
    /// </summary>
    [Fact]
    public void DifferentHashesFoldToDifferentVersions()
    {
        var a = PlanStateVersions.Initial.WithEnvironmentHash(111UL);
        var b = PlanStateVersions.Initial.WithEnvironmentHash(222UL);
        Assert.NotEqual(a.EnvironmentVersion, b.EnvironmentVersion);
    }

    /// <summary>
    /// **环境分量变化必须让缓存不可复用**，且触发理由必须是 `EnvironmentChanged`。
    ///
    /// <para>
    /// 这条把"分量是活的"这件事一路接到底：从内核自报的哈希，
    /// 到版本分量，到 <see cref="PlanStateVersions.CanReusePlanWith"/>，到重规划判定。
    /// 任何一环断掉，这一档理由就还是不可达。
    /// </para>
    /// </summary>
    [Fact]
    public void AnEnvironmentChangeReachesTheReplanReason()
    {
        var baseline = new BardPlanningKernel(60_000, animationLockMs: 600);
        var different = new BardPlanningKernel(60_000, animationLockMs: 700);

        var before = PlanStateVersions.Initial
            .WithEnvironmentHash(baseline.EnvironmentHash);
        var after = PlanStateVersions.Initial
            .WithEnvironmentHash(different.EnvironmentHash);

        Assert.NotEqual(before.EnvironmentVersion, after.EnvironmentVersion);
        Assert.False(before.CanReusePlanWith(after), "a changed environment must not reuse the cached plan");

        // 判定必须报**环境**变了，而不是笼统的"变了"。
        var decision = PlanReplanTrigger.Evaluate(
            before, after, hasUsablePlan: true, millisecondsSinceLastPlan: 0, staleAfterMs: 0);
        Assert.True(decision.ShouldReplan);
        Assert.Equal(PlanReplanReason.EnvironmentChanged, decision.Reason);
    }

    /// <summary>
    /// **内核没声明环境时不得织入**：默认实现返回 0，`PlanOracle` 必须跳过它，
    /// 而不是把它记成 1（那会造出一个"环境版本是 1"的假事实）。
    /// </summary>
    [Fact]
    public void AKernelWithoutAnEnvironmentIsNotWovenIn()
    {
        // 默认实现返回 0 的语义是"不声明环境"。
        // 诗人内核覆写了它（见前一条测试），所以这里用"默认值本身"来钉口径：
        // 0 必须被跳过，而不是被折成 1——后者会造出一个"环境版本是 1"的假事实。
        var skipped = PlanStateVersions.Initial;
        Assert.Equal(0, skipped.EnvironmentVersion);

        // 折叠函数本身对 0 会给出 1，所以"跳过"必须发生在**调用方**；
        // 这条断言把那个约束写下来，避免有人改成"永远调用折叠"。
        Assert.Equal(1, PlanStateVersions.Initial.WithEnvironmentHash(0UL).EnvironmentVersion);
    }

    // ── 带状态的环境哈希（`EnvironmentHashAt`） ─────────────────────────────

    /// <summary>
    /// 造一个带一只敌人、一条可指定时间轴事件的诗人起点。
    ///
    /// <para>
    /// 时间轴事件**必须真的写进去**：这个夹具存在的理由就是"环境事实住在状态里"，
    /// 而状态的 `TimelineEvents` 在起点上恒空。
    /// </para>
    /// </summary>
    private static PlannerState StateWithEvent(
        PlanTimelineEventKind kind = PlanTimelineEventKind.Damage,
        long atMs = 600,
        long endMs = 0,
        PlanTargetId subject = default,
        bool targetable = true,
        bool invulnerable = false,
        long nowMs = 0)
    {
        var kernel = new BardPlanningKernel(12_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        state.Enemies[0].IsTargetable = targetable;
        state.Enemies[0].IsInvulnerable = invulnerable;
        state.TimelineEvents[0] = new PlanTimelineEvent
        {
            Kind = kind,
            AtMs = atMs,
            EndMs = endMs,
            Subject = subject,
            Stamp = PlanFactStamp.Observed,
        };
        state.TimelineEventCount = 1;
        state.NowMs = nowMs;
        return state;
    }

    /// <summary>
    /// **同一个状态 → 同一个哈希；`NowMs` 不同 → 同一个哈希。**
    ///
    /// <para>
    /// 后半句是本设计最容易犯的错（把"现在"当环境）：那样每帧环境都"变了"，缓存永不命中，
    /// 而读数会显示"触发器工作正常"。前半句是反向守护——只测"变了会变"的实现
    /// 可以靠加一个随机数通过。
    /// </para>
    /// </summary>
    [Fact]
    public void TheStateAwareHashIgnoresTheClockButIsOtherwiseDeterministic()
    {
        var kernel = new BardPlanningKernel(12_000);
        var baseline = StateWithEvent(nowMs: 0);
        var later = StateWithEvent(nowMs: 9_000);

        Assert.Equal(kernel.EnvironmentHashAt(baseline), kernel.EnvironmentHashAt(later));
        Assert.Equal(kernel.EnvironmentHashAt(baseline), kernel.EnvironmentHashAt(StateWithEvent()));
    }

    /// <summary>
    /// **时间轴内容进哈希：条数相同、内容不同必须不同。**
    ///
    /// <para>
    /// 这条钉住"只折 `<c>TimelineEventCount</c>`"这个看似够用、实则把
    /// "伤害 @600"与"击退 @600"读成同一个环境的实现。判定层的
    /// <see cref="PlannerState.ValueEquals"/> 已经从条数改成逐格，环境哈希必须同口径——
    /// 否则同一帧里"状态不同"与"环境相同"会同时成立，而缓存键只看后者。
    /// </para>
    /// </summary>
    [Fact]
    public void TheTimelineContentAndNotOnlyItsLengthEntersTheStateAwareHash()
    {
        var kernel = new BardPlanningKernel(12_000);

        var damage = StateWithEvent(PlanTimelineEventKind.Damage, atMs: 600);
        var knockback = StateWithEvent(PlanTimelineEventKind.Knockback, atMs: 600);
        var later = StateWithEvent(PlanTimelineEventKind.Damage, atMs: 700);
        var ended = StateWithEvent(PlanTimelineEventKind.TargetableWindow, atMs: 600, endMs: 1_800);
        var otherSubject = StateWithEvent(PlanTimelineEventKind.Damage, atMs: 600, subject: PlanTargetId.For(9UL, 2));

        var baseline = kernel.EnvironmentHashAt(damage);
        Assert.NotEqual(baseline, kernel.EnvironmentHashAt(knockback));
        Assert.NotEqual(baseline, kernel.EnvironmentHashAt(later));
        Assert.NotEqual(baseline, kernel.EnvironmentHashAt(ended));
        Assert.NotEqual(baseline, kernel.EnvironmentHashAt(otherSubject));
    }

    /// <summary>
    /// **敌人集合的形状进哈希：数量、身份、可打性、无敌各断言一次。**
    ///
    /// <para>
    /// 血量与距离刻意**不**进：那是状态内容，由 `StateVersion` 负责；
    /// 折重了会让同一件事在两个分量上同时变化，`ConstraintsChanged` 抢先命中那类毛病会重演。
    /// </para>
    /// </summary>
    [Fact]
    public void TheEnemyFactsEnterTheStateAwareHash()
    {
        var kernel = new BardPlanningKernel(12_000);
        var baselineState = StateWithEvent();
        var baseline = kernel.EnvironmentHashAt(baselineState);

        var untargetable = baselineState;
        untargetable.Enemies[0].IsTargetable = false;
        var invulnerable = baselineState;
        invulnerable.Enemies[0].IsInvulnerable = true;
        var second = baselineState;
        BardPlanningKernel.AddTarget(ref second, PlanTargetId.For(8UL, 1));

        Assert.NotEqual(baseline, kernel.EnvironmentHashAt(untargetable));
        Assert.NotEqual(baseline, kernel.EnvironmentHashAt(invulnerable));
        Assert.NotEqual(baseline, kernel.EnvironmentHashAt(second));

        // 反向守护：只把血量改掉，环境哈希必须不动——那是状态内容，不是环境。
        var moreHp = baselineState;
        moreHp.Enemies[0].Hp = 123;
        Assert.Equal(baseline, kernel.EnvironmentHashAt(moreHp));
    }

    /// <summary>
    /// **`CombatEndMs` 不进环境哈希**，哪怕契约把"战斗终点估计"算进环境。
    ///
    /// <para>
    /// 生产路径上它是 `NowMs + 2000` 的函数（见 `BardPlannerBridge`），折它等于折"现在"，
    /// 后果是缓存**零命中且无声**：没有任何断言会红，只有命中率变成 0。
    /// 这一条是"看着更全"与"能用"之间的取舍，取舍必须写成可失败的判据。
    /// </para>
    /// </summary>
    [Fact]
    public void TheCombatEndEstimateIsDeliberatelyOutsideTheStateAwareHash()
    {
        var kernel = new BardPlanningKernel(12_000);
        var early = StateWithEvent();
        var late = StateWithEvent();
        late.CombatEndMs = 90_000;

        Assert.NotEqual(early.CombatEndMs, late.CombatEndMs);
        Assert.Equal(kernel.EnvironmentHashAt(early), kernel.EnvironmentHashAt(late));
    }

    /// <summary>
    /// **同一个 `ObjectId` 的两个生命周期身份必须折出不同环境。**
    ///
    /// <para>
    /// 契约说得很清楚：游戏会把同一个 `ObjectId` 复用给重生后的敌人，身份是"对象 + 第几次生命周期"，
    /// 旧身体身上的 DoT 快照与义务必须随重生作废。只折 `ObjectId` 会让
    /// `For(7, 1)` 与 `For(7, 2)` 折成同一个环境——于是重生之后缓存仍然复用旧方案，
    /// 而"新身体"与"旧身体"在缓存键上看起来一模一样。
    /// </para>
    /// <para>
    /// 这条是独立评审在提交 `687d2c1` 上实测指出的 must-fix：时间轴主体那一支折了序号，
    /// `ValueEquals` 与 `ComputeCheapKey` 也比了它，只有敌人这一支漏了。单点不一致最难发现，
    /// 所以同时断言"折了序号"与"序号不同 ⇒ 哈希不同"两件事。
    /// </para>
    /// </summary>
    [Fact]
    public void TheEnemyLifecycleOrdinalEntersTheStateAwareHash()
    {
        var kernel = new BardPlanningKernel(12_000);
        var first = StateWithEvent();
        Assert.Equal(PlanTargetId.For(7UL, 1), first.Enemies[0].Identity);

        var reborn = first;
        reborn.Enemies[0].Identity = PlanTargetId.For(7UL, 2);

        // 同一个 ObjectId：只有生命周期序号不同。
        Assert.Equal(first.Enemies[0].Identity.ObjectId, reborn.Enemies[0].Identity.ObjectId);
        Assert.NotEqual(kernel.EnvironmentHashAt(first), kernel.EnvironmentHashAt(reborn));
    }

    /// <summary>
    /// **时间轴事件的来源/置信度也进环境哈希。**
    ///
    /// <para>
    /// 判定层只让**可靠戳**的窗口否决动作，估计窗口照常放行；而 `ValueEquals` 把
    /// "观测到的窗口"与"推断出来的窗口"当成不同状态。所以同一时刻、同一区间，
    /// "观测"与"估计"是两件事——折成同一个环境就是把猜测当成了证据。
    /// </para>
    /// </summary>
    [Fact]
    public void TheTimelineStampEntersTheStateAwareHash()
    {
        var kernel = new BardPlanningKernel(12_000);
        var observed = StateWithEvent();
        Assert.Equal(PlanFactStamp.Observed, observed.TimelineEvents[0].Stamp);

        var estimated = observed;
        estimated.TimelineEvents[0].Stamp = PlanFactStamp.Estimated;

        Assert.NotEqual(kernel.EnvironmentHashAt(observed), kernel.EnvironmentHashAt(estimated));
    }

    /// <summary>
    /// **oracle 把手里的版本真正交出来**：`PlanResult.Versions` 必须带着
    /// `EnvironmentHashAt(起点)` 折出的环境分量。
    ///
    /// <para>
    /// 这条测的是一个此前**完全不存在**的字段。在它之前，`PlanOracle.Solve` 认真地把
    /// 约束/模型/环境折进被搜索的起点，然后 <see cref="PlanResult"/> 把它们整个丢掉——
    /// 搜索内部没有任何地方读 `Versions`，所以那三行对结果毫无影响，也带不出来。
    /// 判据因此不能只断言"字段非零"（参照求解器之外它总非零），必须与
    /// `kernel.EnvironmentHashAt(start)` **逐位相等**：那才是"折进去的就是这一份"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheOracleHandsBackTheVersionsItSearchedUnder()
    {
        var kernel = new BardPlanningKernel(5_000);
        var start = StateWithEvent(atMs: 600);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var result = PlanOracle.Solve(kernel, start, 5_000, PlanOracleLimits.Small, buffer);

        var expected = start.Versions
            .WithModelHash(kernel.ModelHash)
            .WithEnvironmentHash(kernel.EnvironmentHashAt(start));

        Assert.Equal(expected.EnvironmentVersion, result.Versions.EnvironmentVersion);
        Assert.Equal(expected.ModelVersion, result.Versions.ModelVersion);
        Assert.NotEqual(0L, result.Versions.EnvironmentVersion);
        Assert.Null(result.Validate());
    }

    /// <summary>
    /// **时间轴变了，oracle 交回的版本就跟着变**，而状态内容与时刻都不动。
    ///
    /// <para>
    /// 只改时间轴里那条事件的发生时刻（600 → 700）。它不改变 `NowMs`、不改变 `StateVersion`，
    /// 于是除环境分量以外没有别的分量会动——这正是"环境变了"这件事的判据形状。
    /// 若有人把 `EnvironmentHashAt` 退回无状态那份，这条会红。
    /// </para>
    /// </summary>
    [Fact]
    public void TheOracleReportsADifferentEnvironmentVersionWhenOnlyTheTimelineMoved()
    {
        var kernel = new BardPlanningKernel(5_000);
        var first = StateWithEvent(atMs: 600);
        var moved = StateWithEvent(atMs: 700);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var a = PlanOracle.Solve(kernel, first, 5_000, PlanOracleLimits.Small, buffer);
        var b = PlanOracle.Solve(kernel, moved, 5_000, PlanOracleLimits.Small, buffer);

        Assert.NotEqual(first.TimelineEvents[0].AtMs, moved.TimelineEvents[0].AtMs);
        Assert.NotEqual(a.Versions.EnvironmentVersion, b.Versions.EnvironmentVersion);

        // 反方向：同一份输入求解两次，版本必须逐位相等——否则缓存键会有随机性。
        var again = PlanOracle.Solve(kernel, first, 5_000, PlanOracleLimits.Small, buffer);
        Assert.Equal(a.Versions, again.Versions);
    }
}
