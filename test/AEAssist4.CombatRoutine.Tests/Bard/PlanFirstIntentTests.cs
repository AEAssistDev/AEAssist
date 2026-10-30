using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using Xunit;
using MemActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// **唯一链的首动作 token 与 lane 路由**（R2.2 的验收网，计划 §5.2 ①②）。
///
/// <para>
/// 计划的原话是"两条 lane 消费同一份不可变首动作 token；GCD 车道在新计划首动作是 oGCD 时
/// 必须返回不决策，不能自行抢选另一招"。这一组把它拆成两层钉住：
/// </para>
/// <list type="number">
/// <item><description>**纯值层**（<see cref="PlanFirstIntentGate"/>）：路由的不对称、版本不符、
/// 过期与"还没到点"各自的结果。它不依赖任何运行时，所以任何一条红都直接指向判据本身。</description></item>
/// <item><description>**接线层**（<see cref="BardPlannerBridge.TryReadFirstIntent"/> 与
/// <see cref="BardPolicy.ResolveGcd"/>）：方案里的首动作真的变成了 token，token 真的让 GCD lane
/// 交出不决策。这一层是"填了但没人读"的唯一防线——纯值层全绿而这一层红的形状在本项目出现过多次。</description></item>
/// </list>
/// <para>
/// 判据一律成对：**没有方案时 GCD lane 照常出手**、**有 oGCD 首动作时它不出手**。只测后一句的话，
/// 一个"GCD lane 永远不决策"的实现也能全绿。
/// </para>
/// </summary>
public sealed class PlanFirstIntentTests
{
    static PlanFirstIntentTests() => TrainingWorld.Configure(allowResearch: true);

    // ── 纯值层：路由 ────────────────────────────────────────────────────────

    /// <summary>
    /// **GCD lane 必须给 oGCD 的首动作让路，oGCD lane 必须不让。**
    ///
    /// <para>
    /// 不对称是机制事实：GCD 一发占掉 GCD 槽与动画锁，那一格里本来能插的 oGCD 就没了；
    /// 反过来 oGCD 不占 GCD 槽，让 oGCD lane 空等只是白丢插槽。把两边写成对称的
    /// "谁不归我就让路"会同时造成两种损失，而且读数上只表现为"少打了几个 oGCD"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheGcdLaneYieldsToAnOgcdFirstIntentAndTheOgcdLaneDoesNot()
    {
        var token = Token(101, PlanIntentLane.Ogcd, planVersion: 7);

        Assert.Equal(
            PlanLaneRouting.Yield,
            PlanFirstIntentGate.Route(in token, PlanIntentLane.Gcd, 1_000, planVersion: 7));
        Assert.True(PlanFirstIntentGate.MustYield(in token, PlanIntentLane.Gcd, 1_000, planVersion: 7));

        Assert.Equal(
            PlanLaneRouting.Own,
            PlanFirstIntentGate.Route(in token, PlanIntentLane.Ogcd, 1_000, planVersion: 7));
        Assert.False(PlanFirstIntentGate.MustYield(in token, PlanIntentLane.Ogcd, 1_000, planVersion: 7));

        // 首动作是 GCD 时，oGCD lane 只能插花，不能顶掉它。
        var gcdToken = Token(16495, PlanIntentLane.Gcd, planVersion: 7);
        Assert.Equal(
            PlanLaneRouting.Weave,
            PlanFirstIntentGate.Route(in gcdToken, PlanIntentLane.Ogcd, 1_000, planVersion: 7));
        Assert.False(PlanFirstIntentGate.MustYield(in gcdToken, PlanIntentLane.Ogcd, 1_000, planVersion: 7));
    }

    /// <summary>
    /// **版本不符就等于没有 token。**
    ///
    /// <para>
    /// 计划换了之后首动作可能从 oGCD 变成 GCD，而 token 还挂着旧的那条。只按时间判活会继续按旧意图
    /// 路由，症状是"改过计划之后第一发还是老样子"。这里两侧都判：同版本照常路由，差一版就回 Free。
    /// </para>
    /// </summary>
    [Fact]
    public void AVersionMismatchMakesTheTokenFree()
    {
        var token = Token(101, PlanIntentLane.Ogcd, planVersion: 7);

        Assert.Equal(
            PlanLaneRouting.Free,
            PlanFirstIntentGate.Route(in token, PlanIntentLane.Gcd, 1_000, planVersion: 8));
        Assert.Equal(
            PlanLaneRouting.Free,
            PlanFirstIntentGate.Route(in token, PlanIntentLane.Ogcd, 1_000, planVersion: 6));
    }

    /// <summary>
    /// **过期 ⇒ 两条 lane 各自判据；没到点 ⇒ 归我但我还不能交。**
    ///
    /// <para>
    /// 这两件事在协议里的后果不同，合成一个布尔就会把"还该等"误读成"没有意图"——
    /// 而那正是计划 §5.2 ⑤ 说的"等待被伪动作顶掉"。
    /// </para>
    /// </summary>
    [Fact]
    public void AnExpiredTokenIsFreeWhileATokenThatIsNotDueYetIsOwnButNotDue()
    {
        var expired = Token(101, PlanIntentLane.Ogcd, planVersion: 7, expiresAtMs: 1_000);
        Assert.False(expired.IsScheduledAt(1_000));
        Assert.Equal(
            PlanLaneRouting.Free,
            PlanFirstIntentGate.Route(in expired, PlanIntentLane.Gcd, 1_000, planVersion: 7));

        var later = Token(101, PlanIntentLane.Ogcd, planVersion: 7, notBeforeMs: 2_000);
        Assert.True(later.IsScheduledAt(1_000));
        Assert.False(later.IsDueAt(1_000));
        Assert.Equal(
            PlanLaneRouting.Own,
            PlanFirstIntentGate.Route(in later, PlanIntentLane.Ogcd, 1_000, planVersion: 7));
        Assert.False(PlanFirstIntentGate.IsDueFor(in later, PlanIntentLane.Ogcd, 1_000, planVersion: 7));
        Assert.True(PlanFirstIntentGate.IsDueFor(in later, PlanIntentLane.Ogcd, 2_000, planVersion: 7));
    }

    /// <summary>空 token 对哪条 lane 都是 Free（"显式作废"与"从来没有"同形）。</summary>
    [Fact]
    public void TheEmptyTokenRoutesNothing()
    {
        var none = PlanFirstIntentToken.None;
        Assert.False(none.IsUsed);
        Assert.False(none.IsScheduledAt(1_000));
        Assert.Equal(
            PlanLaneRouting.Free,
            PlanFirstIntentGate.Route(in none, PlanIntentLane.Gcd, 1_000, planVersion: 0));
        Assert.Equal(
            PlanLaneRouting.Free,
            PlanFirstIntentGate.Route(in none, PlanIntentLane.Ogcd, 1_000, planVersion: 0));
    }

    // ── 接线层：桥怎么签 token ───────────────────────────────────────────────

    /// <summary>
    /// **没有方案就不签 token。**
    ///
    /// <para>
    /// 这条守着"生产上缓存恒空"的现状：`BardPolicyOptions.Clock` 为 null 时回路不构造，
    /// 于是缓存里永远没有方案。此时两条 lane 必须回到各自判据——一个"没方案也签一个默认首动作"的
    /// 实现会让 GCD lane 在整场里永久让路。
    /// </para>
    /// </summary>
    [Fact]
    public void TheBridgeSignsNoTokenWithoutAPlan()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));

        Assert.False(bridge.TryReadFirstIntent(3_000, planVersion: 1, out var token));
        Assert.False(token.IsUsed);
    }

    /// <summary>
    /// **方案里的首个动作真的被签成 token**：动作 id、lane、目标、版本逐项来自那条方案。
    ///
    /// <para>
    /// 夹具刻意填出 `ExecutionWindow`（GCD 已就绪、动画锁为零）并配置了动作表：
    /// 不这么做的话投影上两个剩余量都是"未知"，而未知一律判不合法——那时这条测试会以
    /// "签不出 token"通过，却什么也没证明。
    /// </para>
    /// </summary>
    [Fact]
    public void TheBridgeSignsTheFirstPlanActionIntoItsLane()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        harness.ConfigureActions(
        [
            new ActionSamplerEntry(new("raging-strikes"), 101, (byte)AEAssist4.CombatRoutine.Contracts.ActionKind.Ogcd, (byte)ActionTargetCompatibility.Self, false),
        ]);

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        Assert.True(harness.Publish(frame =>
        {
            var ready = frame with
            {
                ExecutionWindow = frame.ExecutionWindow with
                {
                    GcdDurationMs = 2_500,
                    GcdRemainingMs = 0,
                    AnimationLockRemainingMs = 0,
                },
            };

            observation.Refresh(ready);
            bridge.AdvanceThroughOneEvent(observation, ready);
        }));

        bridge.AdoptPlan(Plan(3_000, burstOgcd: true, lane: PlanActionKind.Ogcd));

        Assert.True(bridge.TryReadFirstIntent(3_000, planVersion: 42, out var token));
        Assert.Equal(101, token.ActionId);
        Assert.Equal(PlanIntentLane.Ogcd, token.Lane);
        Assert.Equal(42, token.PlanVersion);
        Assert.Equal(3_000, token.FrameMs);
        Assert.True(token.Target.IsNone, "a self-targeted action must not carry an enemy identity");

        // 有效期是**一格 GCD**：上界存在（防死锁），不是"缓存了几毫秒"的猜测。
        Assert.Equal(3_000 + bridge.ProjectedState.GcdDurationMs, token.ExpiresAtMs);
        Assert.True(token.IsValidAt(3_000, 42));
        Assert.False(token.IsValidAt(token.ExpiresAtMs, 42));

        // 已经越过视界的方案不签。
        Assert.False(bridge.TryReadFirstIntent(token.ExpiresAtMs + 100_000, planVersion: 42, out var stale));
        Assert.False(stale.IsUsed);
    }

    /// <summary>
    /// **首个动作在当前状态下不合法就不签**：过期方案不许当成实时意图。
    ///
    /// <para>
    /// 判据是"同一个桥、同一条方案，只把投影推到 GCD 还在转的那一帧"。
    /// 不判这条的话，一个目标已经死了的方案会继续让 GCD lane 让路整整一格。
    /// </para>
    /// </summary>
    [Fact]
    public void TheBridgeRefusesToSignAnActionThatIsNoLongerLegal()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        harness.ConfigureActions(
        [
            new ActionSamplerEntry(new("raging-strikes"), 101, (byte)AEAssist4.CombatRoutine.Contracts.ActionKind.Ogcd, (byte)ActionTargetCompatibility.Self, false),
        ]);

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        Assert.True(harness.Publish(frame =>
        {
            var busy = frame with
            {
                ExecutionWindow = frame.ExecutionWindow with
                {
                    GcdDurationMs = 2_500,
                    GcdRemainingMs = 1_200,
                    // 动画锁仍在转 ⇒ 内核不放行**任何**动作（GCD 与 oGCD 一样）。
                    AnimationLockRemainingMs = 600,
                },
            };

            observation.Refresh(busy);
            bridge.AdvanceThroughOneEvent(observation, busy);
        }));

        bridge.AdoptPlan(Plan(3_000, burstOgcd: true, lane: PlanActionKind.Ogcd));

        Assert.False(bridge.TryReadFirstIntent(3_000, planVersion: 1, out var token));
        Assert.False(token.IsUsed);
    }

    // ── 接线层：lane 真的让路 ────────────────────────────────────────────────

    /// <summary>
    /// **有 oGCD 首动作时 GCD lane 交出不决策，没有时照常出手。**
    ///
    /// <para>
    /// 这一条是计划 §5.2 ② 的验收判据本身（边界文档 `brd-top20-boundary-v1.md` 的必测项
    /// "GCD 车道在 oGCD 为首动作时必须返回不决策"）。两侧都问的是**真实提交路径**
    /// （<see cref="BardPolicy.ResolveGcd"/>），不是候选诊断面。
    /// </para>
    /// <para>
    /// 两条策略必须各持一份 <see cref="BardPolicy"/>：让路状态与计划缓存都是实例状态，
    /// 复用一份的话"没方案时的基线"已经被上一条测试的令牌污染。
    /// </para>
    /// </summary>
    [Fact]
    public void TheGcdLaneReturnsNoDecisionWhileAnOgcdFirstIntentIsLive()
    {
        var frame = Observe(WorldWithBothDots());
        var nowMs = frame.Header.SampledAtMs;

        // ① 基线：没有方案时，GCD lane 真的会出手。
        var baseline = BardPolicy.Create(BardTuning.Prior);
        Assert.Equal(ResolverOutcome.Execute, baseline.ResolveGcd(frame).Outcome);
        Assert.False(baseline.LastGcdYieldedToFirstIntent);

        // ② 同一帧、同一条 world，只多了一条"先打猛者"的方案：GCD lane 必须让路。
        var yielding = BardPolicy.Create(BardTuning.Prior);
        yielding.AdoptPlan(Plan(nowMs, burstOgcd: true, lane: PlanActionKind.Ogcd));

        var result = yielding.ResolveGcd(frame);
        Assert.Equal(ResolverOutcome.NoDecision, result.Outcome);
        Assert.True(yielding.LastGcdYieldedToFirstIntent);
        Assert.False(yielding.HasGcd);

        // token 本身也要读得到：让路不是"恰好没候选"，而是有一条可解释的意图。
        Assert.True(yielding.FirstIntent.IsUsed);
        Assert.Equal(PlanIntentLane.Ogcd, yielding.FirstIntent.Lane);
    }

    /// <summary>
    /// **首动作是 GCD 时 GCD lane 不让路。**
    ///
    /// <para>
    /// 上一条只证明"oGCD 意图会让路"。缺这一条的话，一个"只要有 token 就让路"的实现
    /// 也会全绿——而那会让整场战斗在每一条方案上白等一格。
    /// </para>
    /// </summary>
    [Fact]
    public void TheGcdLaneDoesNotYieldToAGcdFirstIntent()
    {
        var frame = Observe(WorldWithBothDots());
        var nowMs = frame.Header.SampledAtMs;

        var policy = BardPolicy.Create(BardTuning.Prior);
        policy.AdoptPlan(Plan(nowMs, burstOgcd: false, lane: PlanActionKind.Gcd));

        Assert.Equal(ResolverOutcome.Execute, policy.ResolveGcd(frame).Outcome);
        Assert.False(policy.LastGcdYieldedToFirstIntent);
        Assert.Equal(PlanIntentLane.Gcd, policy.FirstIntent.Lane);
    }

    /// <summary>
    /// **token 每帧重签、版本每帧递增，上一帧的那张不许沿用。**
    ///
    /// <para>
    /// 这是"不跨帧沿用"的机械保证：就算方案与动作完全相同，版本也不同，于是
    /// <see cref="PlanFirstIntentToken.IsValidAt"/> 对旧 token 为假。没有这条的话，
    /// 一个方案会在宿主多次拒绝同一发之后仍然让路（死锁的另一个入口）。
    /// </para>
    /// </summary>
    [Fact]
    public void ANewFrameResignsTheTokenWithANewVersion()
    {
        var world = WorldWithBothDots();
        var firstFrame = Observe(world);
        var policy = BardPolicy.Create(BardTuning.Prior);
        policy.AdoptPlan(Plan(firstFrame.Header.SampledAtMs, burstOgcd: true, lane: PlanActionKind.Ogcd));

        policy.ResolveGcd(firstFrame);
        var first = policy.FirstIntent;
        var firstVersion = policy.IntentVersion;
        Assert.True(first.IsUsed);

        world.Advance(100);
        policy.ResolveGcd(Observe(world));

        Assert.True(policy.IntentVersion > firstVersion, "the intent version must advance every frame");
        Assert.False(first.IsValidAt(first.FrameMs, policy.IntentVersion));
        Assert.True(policy.FirstIntent.IsUsed);
        Assert.NotEqual(firstVersion, policy.FirstIntent.PlanVersion);
    }

    /// <summary>
    /// **换一场（`BardPolicy.Reset`）必须当场作废 token。**
    ///
    /// <para>
    /// 缓存由桥的 `Reset` 清掉，但 token 是一个**值副本**：不显式清的话，它在下一帧重签之前仍然挂着
    /// 上一场的动作与版本号，而"新一场的第一发按上一场的计划走"正是 §5.2 ⑥ 点名的那一格。
    /// 判据两侧：Reset 之前 token 在用、之后立刻不在用，且版本仍然单调递增。
    /// </para>
    /// </summary>
    [Fact]
    public void ANewRotationInvalidatesTheSignedToken()
    {
        var frame = Observe(WorldWithBothDots());
        var policy = BardPolicy.Create(BardTuning.Prior);
        policy.AdoptPlan(Plan(frame.Header.SampledAtMs, burstOgcd: true, lane: PlanActionKind.Ogcd));

        policy.ResolveGcd(frame);
        Assert.True(policy.FirstIntent.IsUsed);
        var beforeReset = policy.IntentVersion;

        policy.Reset();

        Assert.False(policy.FirstIntent.IsUsed);
        Assert.True(policy.IntentVersion > beforeReset, "invalidating must still advance the version");
    }

    // ── 归属：token 决定选招（R4.3）─────────────────────────────────────────

    /// <summary>
    /// **首动作归本 lane 时，GCD 这一发就是方案说的那一发**，不是搜索选的那一发（计划 §5.2 ①②，R4.3）。
    ///
    /// <para>
    /// 这是本轮之前缺的那一环：token 只影响"要不要让路"，而"该出哪一手"仍由束搜索各算一次。
    /// 夹具因此刻意让方案里那一发与搜索的首选不同——**两条 DoT 都很新时，搜索不会选伶牙俐齿**
    /// （重上等于白丢两跳），而方案说"先补伶牙俐齿"。判据成对：
    /// </para>
    /// <list type="bullet">
    /// <item><description>没有方案：搜索出手，`LastGcdFromFirstIntent` 为假，动作**不是**伶牙俐齿；</description></item>
    /// <item><description>有方案：出手的是伶牙俐齿，`LastGcdFromFirstIntent` 为真，且 `LastGcdScore` 是 `NaN`
    /// ——那一发没经过搜索，报一个分数会让"这一发是搜出来的"这个前提在读数上悄悄成立。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void TheOwnedGcdLaneEmitsTheActionThePlanSays()
    {
        var frame = Observe(WorldWithBothDots());
        var nowMs = frame.Header.SampledAtMs;

        // ① 基线：没有方案时搜索出手，而它选的不是伶牙俐齿。
        var baseline = BardPolicy.Create(BardTuning.Prior);
        var baselineResult = baseline.ResolveGcd(frame);
        Assert.Equal(ResolverOutcome.Execute, baselineResult.Outcome);
        Assert.False(baseline.LastGcdFromFirstIntent);
        Assert.NotEqual(BardAction.IronJaws, baseline.LastGcd);

        // ② 同一帧、同一条 world，只多了一条"先补伶牙俐齿"的方案：这一发必须由方案决定。
        var planned = BardPolicy.Create(BardTuning.Prior);
        planned.AdoptPlan(GcdPlan(nowMs, BardAction.IronJaws));

        var result = planned.ResolveGcd(frame);
        Assert.Equal(ResolverOutcome.Execute, result.Outcome);
        Assert.True(planned.LastGcdFromFirstIntent, "the plan's first action must decide this lane's action");
        Assert.Equal(BardAction.IronJaws, planned.LastGcd);
        Assert.True(float.IsNaN(planned.LastGcdScore), "a plan-decided action did not go through the search");
        Assert.False(planned.LastGcdYieldedToFirstIntent, "owning the token is not yielding to it");

        // token 本身也要读得到，且目标真的带上了生命周期身份（不是"当前目标"这类代称）。
        Assert.True(planned.FirstIntent.IsUsed);
        Assert.Equal(PlanIntentLane.Gcd, planned.FirstIntent.Lane);
        Assert.False(planned.FirstIntent.Target.IsNone);
    }

    /// <summary>
    /// **一步方案交出去之后就不能再签同一发。**
    ///
    /// <para>
    /// 首动作 token 的契约是"这一帧该由哪条 lane 交出哪一个动作"。它说"哪一个"，
    /// 就隐含"交出去之后这一步就过去了"——否则同一条方案会在它的整个视界里
    /// 每帧重签同一发，而视界是 2 秒（约三到四发 GCD）。
    /// </para>
    /// <para>
    /// 第一帧消费首动作，第二帧（跨过一整格 GCD、视界远未到期）必须**不再**由那条方案决定。
    /// 判据两侧：第一帧 `LastGcdFromFirstIntent` 真、第二帧假。
    /// </para>
    /// <para>
    /// <b>这条测试撞过两次假绿，两条理由都是独立判据，与游标无关，所以必须各自排除：</b>
    /// 用 `GcdPlan` 自带的两秒视界时，第二帧不签是因为"越过视界"；把视界放长到二十秒
    /// 但只推进 600 ms 时，第二帧不签是因为"GCD 还没转好、内核判不合法"。两者都会让
    /// 一条**完全不推进游标**的实现通过。只有视界远长于测试跨度 **加** 跨过一整格 GCD
    /// 之后仍然重签，才是游标的问题。
    /// </para>
    /// </summary>
    [Fact]
    public void AConsumedStepIsNotSignedAgainOnTheNextFrame()
    {
        var world = WorldWithBothDots();
        var firstFrame = Observe(world);
        var nowMs = firstFrame.Header.SampledAtMs;

        var planned = BardPolicy.Create(BardTuning.Prior);
        // **视界必须远长于测试跨过的时间**：拿 `GcdPlan` 的两秒视界会测不到游标——
        // 第二帧之所以不再由方案决定，会是因为"越过视界"这条早就在的判据，
        // 而不是因为那一步被消费掉了。这里给二十秒。
        planned.AdoptPlan(WithHorizon(GcdPlan(nowMs, BardAction.IronJaws), nowMs + 20_000));

        Assert.Equal(ResolverOutcome.Execute, planned.ResolveGcd(firstFrame).Outcome);
        Assert.True(planned.LastGcdFromFirstIntent, "the first frame must be decided by the plan");
        Assert.Equal(BardAction.IronJaws, planned.LastGcd);

        // 同一发真的打出去（否则第二帧看到的还是"没打过"，本测试就测不到游标）。
        Assert.True(Use(world, BardAction.IronJaws), "the dummy must accept Iron Jaws");
        // **必须跨过一格 GCD**：只推进几百毫秒的话，第二帧之所以不签，是因为 GCD 还没转好、
        // 内核判不合法——那同样是"越过视界"之外的一条独立理由。要撞的是游标，就得让
        // 首动作在第二帧**完全合法**。
        world.Advance(2_600);

        var secondFrame = Observe(world);
        planned.ResolveGcd(secondFrame);
        Assert.False(
            planned.LastGcdFromFirstIntent,
            "the single-step plan has been consumed; re-signing it decides the same action twice");
    }

    /// <summary>
    /// **方案里的动作在本包动作表里查不到时，退回搜索**（R4.3）。
    ///
    /// <para>
    /// 共享内核可以合法地产生包不认识的动作 id（将来的别的职业、或者一条坏方案）。那时
    /// "退回搜索"是对的，"硬塞进 lane"会让宿主拒一发它看不懂的动作。判据：同一条 world、
    /// 同一种方案形状，只把动作 id 换成一个不在表里的值，于是这一发与基线逐位相同。
    /// </para>
    /// </summary>
    [Fact]
    public void AnActionIdThePackageDoesNotKnowFallsBackToTheSearch()
    {
        var frame = Observe(WorldWithBothDots());
        var nowMs = frame.Header.SampledAtMs;

        var baseline = BardPolicy.Create(BardTuning.Prior);
        Assert.Equal(ResolverOutcome.Execute, baseline.ResolveGcd(frame).Outcome);

        var planned = BardPolicy.Create(BardTuning.Prior);
        planned.AdoptPlan(GcdPlan(nowMs, actionId: 999_999));

        Assert.Equal(ResolverOutcome.Execute, planned.ResolveGcd(frame).Outcome);
        Assert.False(planned.LastGcdFromFirstIntent, "an unknown action id must not be forced into the lane");
        Assert.Equal(baseline.LastGcd, planned.LastGcd);
    }

    /// <summary>
    /// **方案指定的目标当帧不可打时，token 根本不签，lane 照常搜。**
    ///
    /// <para>
    /// 这是"目标带生命周期身份"那条契约的可执行判据。序号 9 的敌人从未出现过，于是
    /// 内核的 <c>IsLegal</c> 在 <c>IndexOfEnemy</c> 上判它不在敌人表里，
    /// <see cref="BardPlannerBridge.TryReadFirstIntent"/> 因此签不出 token。
    /// </para>
    /// <para>
    /// <b>这条测试钉的是第一道判据（内核合法性），不是 lane 层的第二道。</b>
    /// 两者都在：lane 层还要再查一次目标身份，因为 token 可能是上一帧签的、目标在这期间死了。
    /// 把第二道单独打红需要构造"token 存在但目标失效"，而 token 的签发本身依赖同一个内核，
    /// 于是在本夹具里做不到——如实记在这里，不假装那条分支被覆盖了。
    /// </para>
    /// </summary>
    [Fact]
    public void APlanNamingATargetThatDoesNotExistIsNeverSigned()
    {
        var frame = Observe(WorldWithBothDots());
        var nowMs = frame.Header.SampledAtMs;

        var baseline = BardPolicy.Create(BardTuning.Prior);
        Assert.Equal(ResolverOutcome.Execute, baseline.ResolveGcd(frame).Outcome);

        var planned = BardPolicy.Create(BardTuning.Prior);
        planned.AdoptPlan(GcdPlan(
            nowMs,
            BardAction.IronJaws,
            PlanTarget.EnemyOf(TrainingWorld.MainTargetObjectId, 9)));

        Assert.Equal(ResolverOutcome.Execute, planned.ResolveGcd(frame).Outcome);
        Assert.False(planned.FirstIntent.IsUsed, "a plan pointing at a dead identity must not be signed at all");
        Assert.False(planned.LastGcdFromFirstIntent);
        Assert.Equal(baseline.LastGcd, planned.LastGcd);
    }

    /// <summary>
    /// **首动作归 oGCD lane 时，oGCD 这一发就是方案说的那一发**（R4.3）。
    ///
    /// <para>
    /// 与 <see cref="TheOwnedGcdLaneEmitsTheActionThePlanSays"/> 成对，覆盖另一条 lane 的
    /// `Own` 分支。缺这一条的话，oGCD 那一半的接线删掉也能全绿——而"两条 lane 都消费同一份
    /// token"正是计划 §5.2 ①② 的原话。
    /// </para>
    /// <para>
    /// 夹具让方案说"先打九天"（`EmpyrealArrow`，有敌对目标），而搜索在没有方案时不会在同一帧
    /// 选它——判据因此是动作身份，不是"有没有出手"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheOwnedOgcdLaneEmitsTheActionThePlanSays()
    {
        var frame = Observe(WorldWithBothDots());
        var nowMs = frame.Header.SampledAtMs;

        var planned = BardPolicy.Create(BardTuning.Prior);
        planned.AdoptPlan(OgcdPlan(nowMs, BardAction.WanderersMinuet));

        // 先问 GCD lane：它必须让路（首动作是 oGCD，不是 GCD）。
        Assert.Equal(ResolverOutcome.NoDecision, planned.ResolveGcd(frame).Outcome);
        Assert.True(planned.LastGcdYieldedToFirstIntent);

        // 再问 oGCD lane：这一发必须由方案决定。
        Assert.Equal((int)BardActions.Of(BardAction.WanderersMinuet).CanonicalId, planned.FirstIntent.ActionId);
        Assert.Equal(PlanIntentLane.Ogcd, planned.FirstIntent.Lane);
        Assert.Equal(planned.IntentVersion, planned.FirstIntent.PlanVersion);
        var result = planned.ResolveOgcd(frame);
        Assert.Equal(ResolverOutcome.Execute, result.Outcome);
        Assert.True(
            planned.LastOgcdFromFirstIntent,
            "the plan's first action must decide this lane's action (rejected: "
            + (planned.LastIntentRejectReason ?? "none")
            + ")");
        Assert.Equal(BardAction.WanderersMinuet, planned.LastOgcd);
        Assert.True(float.IsNaN(planned.LastOgcdScore), "a plan-decided action did not go through the search");
    }

    /// <summary>
    /// **生产装配下方案由 owner 自己产出，不是靠测试手工塞进去的。**
    ///
    /// <para>
    /// 前几条测试都走 <c>AdoptPlan</c>，那证明的是"给一条方案，两条 lane 会用"。它证不到
    /// 另一半：**生产里真的有人产出方案**。这一条把两边接上——只给一个亚帧时钟（生产装配
    /// 在有 `ICombatRoutineClock` 时就是这样），让 `Refresh` 每帧跑一次执行回路，
    /// 然后问：回路有没有请求过重规划、有没有真的接受过方案、接受之后 token 有没有签出来。
    /// </para>
    /// <para>
    /// 不断言"一定签得出来"：预算 800µs 内能否交出完整轨迹取决于机器。判据是
    /// <b>回路跑起来了，且每次尝试都有归宿</b>（`PlansAdopted + EmptyPlanAttempts == PlanAttempts`），
    /// 以及"一旦接受了方案，签发的路径就是通的"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheOwnerProducesThePlanTheLanesConsume()
    {
        var world = WorldWithBothDots();
        var clock = new OwnerClock();
        var planned = BardPolicy.Create(new BardPolicyOptions { Tuning = BardTuning.Prior, Clock = clock });

        Assert.True(planned.PlannerLoopEnabled, "a clock must switch the execution loop on");

        // 连着跑若干帧，每帧推 250 ms：回路有足够机会请求重规划。
        for (var frame = 0; frame < 20; frame++)
        {
            world.Advance(frame == 0 ? 100 : 250);
            clock.AdvanceMs(250);
            var observed = Observe(world);
            planned.ResolveGcd(observed);
            planned.ResolveOgcd(observed);
        }

        Assert.True(
            planned.PlanAttempts > 0,
            $"the owner never ran a search: loop={planned.PlannerLoopEnabled}");
        Assert.Equal(
            planned.PlanAttempts,
            planned.PlansAdopted + planned.EmptyPlanAttempts);

        // **实测读数**（20 帧 × 250 ms，本夹具）：`attempts=20 adopted=20 empty=0`。
        // 所以这里能钉住"真的产出了方案"，而不是只钉"回路跑起来了"——
        // 后者一个 `PlanAttempts > 0` 就够，而"没人接受"同样会满足它。
        Assert.True(
            planned.PlansAdopted > 0,
            $"the owner never adopted a plan: attempts={planned.PlanAttempts} "
            + $"adopted={planned.PlansAdopted} empty={planned.EmptyPlanAttempts}");

        // 接受过方案之后，签发的路径必须是通的：版本涨了、且 token 的版本与当前版本同源。
        Assert.True(planned.IntentVersion > 0, "a frame with an adopted plan must still sign");
        Assert.Equal(planned.IntentVersion, planned.FirstIntent.PlanVersion);
    }

    /// <summary>
    /// **方案回路只产方案、不驱动执行——这是当前如实存在的缺口，不是待修的 bug 报告。**
    ///
    /// <para>
    /// `BardPlannerBridge.AdvanceThroughOneEvent` 只跑回路、**丢弃它交出的 `next`**。
    /// 2026-10-30 试过接上（采用 `next` 并让 `AdvanceToNextEvent` 让路），结果是回路
    /// 一步都执行不了，所以整段撤回。原因是两个前提互斥：
    /// </para>
    /// <list type="number">
    /// <item><description>每帧第一步是重新 `Project(...)`，把 `NowMs` 钉在**本帧**时刻；</description></item>
    /// <item><description>缓存里的方案建在**上一帧**的锚点上，它的推进步是绝对时刻
    /// （实测 `adv->5900`，而 `now=5650`）；</description></item>
    /// <item><description>`PlanExecutionLoop.StepAdvance` 用内核在**当前**状态重新导出下一个事件
    /// （实测 7650，就是视界本身），与方案记的 5900 不等即判 `LateArrival` + `StalePlan`，
    /// 游标原地不动 ⇒ 每帧"方案可用 → 执行时判晚到 → 重算"，`StepsExecuted` 恒为 0。</description></item>
    /// </list>
    /// <para>
    /// 所以这条测试钉的是**缺口的存在**：`PlansAdopted` 涨、`LoopStepsExecuted` 恒 0、
    /// 出口恒是 `NeedsPlan`。它变红有两种可能，都要先查清再改判据：
    /// 谁真的把回路接上了（那时该换成正向断言），或者回路连方案都产不出来了。
    /// </para>
    /// <para>
    /// 详见 `docs/ai-acr/negative-results.md` 的对应小节。
    /// </para>
    /// </summary>
    [Fact]
    public void ThePlanLoopProducesPlansButItsStepsAreDiscarded()
    {
        var world = WorldWithBothDots();
        var clock = new OwnerClock();
        var planned = BardPolicy.Create(new BardPolicyOptions { Tuning = BardTuning.Prior, Clock = clock });

        Assert.True(planned.PlannerLoopEnabled, "a clock must switch the execution loop on");

        for (var frame = 0; frame < 20; frame++)
        {
            world.Advance(frame == 0 ? 100 : 250);
            clock.AdvanceMs(250);
            var observed = Observe(world);
            planned.ResolveGcd(observed);
            planned.ResolveOgcd(observed);
        }

        // 方案侧是活的：每帧都在预算内产出并被接受。
        Assert.True(
            planned.PlansAdopted > 0,
            $"the owner never adopted a plan: attempts={planned.PlanAttempts}");

        // 执行侧是死的：丢弃 `next` 的直接后果。
        Assert.Equal(0, planned.LoopStepsExecuted);
        Assert.Equal(0, planned.LoopProvisionalExecutions + planned.LoopConclusiveExecutions);
        Assert.Equal(PlanLoopOutcome.NeedsPlan, planned.LastLoopOutcome);

        // **`StalePlan` 是这条缺口的指纹**：不是"没方案"（那是 `ColdStart`），
        // 而是"方案在、但每帧都被判成已经过时"。它一变，说明 StepAdvance 的
        // 时刻比对行为被改过，上面的解释就得重写。
        Assert.Equal(PlanReplanReason.StalePlan, planned.LastLoopReplanReason);
    }

    // ── 夹具 ────────────────────────────────────────────────────────────────

    private static PlanFirstIntentToken Token(
        int actionId,
        PlanIntentLane lane,
        long planVersion,
        long notBeforeMs = PlannerClock.UnknownMs,
        long expiresAtMs = 5_000)
    {
        return new PlanFirstIntentToken(
            actionId,
            lane,
            notBeforeMs,
            expiresAtMs,
            PlanTargetId.None,
            planVersion,
            FrameMs: 1_000);
    }

    /// <summary>
    /// 一条**只有一步的 GCD 方案**：首动作是给定的某个诗人动作（默认伶牙俐齿），目标默认本场主目标。
    ///
    /// <para>
    /// 与 <see cref="Plan"/> 分开是因为"token 决定选招"那几条要**指定动作与目标**，
    /// 而 <see cref="Plan"/> 只区分"oGCD 还是 GCD"。动作 id 一律取
    /// <see cref="BardActions"/> 里的规范 id——方案里的 id 就是机制侧 id，包按它反查。
    /// </para>
    /// </summary>
    private static PlanCacheEntry GcdPlan(long nowMs, BardAction action, PlanTarget? target = null)
        => GcdPlan(nowMs, (int)BardActions.Of(action).CanonicalId, target);

    /// <summary>换掉一条方案的视界。游标类判据必须把"越过视界"这条独立理由排除掉。</summary>
    private static PlanCacheEntry WithHorizon(PlanCacheEntry entry, long horizonMs) =>
        entry with { HorizonMs = horizonMs };

    private static PlanCacheEntry GcdPlan(long nowMs, int actionId, PlanTarget? target = null)
    {
        var planAction = new PlanAction(
            actionId,
            PlanActionKind.Gcd,
            target ?? PlanTarget.EnemyOf(TrainingWorld.MainTargetObjectId, 1));

        return new PlanCacheEntry(
            PlanStateVersions.Initial,
            [PlanStep.FromAction(planAction)],
            nowMs,
            nowMs + 2_000,
            Score: 0f);
    }

    /// <summary>
    /// 一条**只有一步的 oGCD 方案**：目标按动作自己的目标形式定（敌对动作带主目标，其余自身）。
    /// 语义与 <see cref="GcdPlan(long, BardAction, PlanTarget?)"/> 对应，只是种类不同。
    /// </summary>
    private static PlanCacheEntry OgcdPlan(long nowMs, BardAction action)
    {
        var def = BardActions.Of(action);
        var target = (PlanTarget?)(def.Target == ActionTargetCompatibility.Hostile
            ? PlanTarget.EnemyOf(TrainingWorld.MainTargetObjectId, 1)
            : null);

        var planAction = new PlanAction(
            (int)def.CanonicalId,
            PlanActionKind.Ogcd,
            target ?? PlanTarget.Self);

        return new PlanCacheEntry(
            PlanStateVersions.Initial,
            [PlanStep.FromAction(planAction)],
            nowMs,
            nowMs + 2_000,
            Score: 0f);
    }

    /// <summary>
    /// 一条**只有一步**的方案：`burstOgcd` 为真时首动作是猛者（oGCD），否则是爆发射击（GCD）。
    ///
    /// <para>
    /// 视界给到 `now + 2 000`：与桥自己的 `EventHorizonMs` 同量级，于是"越过视界"与
    /// "下一个事件还没到"不会在这条方案的判据上混淆。
    /// </para>
    /// </summary>
    private static PlanCacheEntry Plan(long nowMs, bool burstOgcd, PlanActionKind lane)
    {
        var action = burstOgcd
            ? new PlanAction(101, PlanActionKind.Ogcd, PlanTarget.Self)
            : new PlanAction(16495, PlanActionKind.Gcd, PlanTarget.EnemyOf(TrainingWorld.MainTargetObjectId, 1));

        Assert.Equal(lane, action.Kind);

        return new PlanCacheEntry(
            PlanStateVersions.Initial,
            [PlanStep.FromAction(action)],
            nowMs,
            nowMs + 2_000,
            Score: 0f);
    }

    // 先双 DoT（各隔一个 GCD）；返回时 GCD 已转好。
    private static SimulatedCombatWorld WorldWithBothDots()
    {
        var world = TrainingWorld.Create();
        Assert.True(Use(world, BardAction.Stormbite), "the dummy must accept Stormbite");
        world.Advance(2_500);
        Assert.True(Use(world, BardAction.CausticBite), "the dummy must accept Caustic Bite");
        world.Advance(2_500);
        world.Advance(100);
        return world;
    }

    private static bool Use(SimulatedCombatWorld world, BardAction action)
    {
        ref readonly var def = ref BardActions.Of(action);
        var target = def.Target == ActionTargetCompatibility.Hostile
            ? TrainingWorld.MainTargetObjectId
            : TrainingWorld.PartyMemberObjectId;
        return world.TryUseAction(def.CanonicalId, MemActionKind.Action, ResolvedActionTarget.ForObjectId(target))
            .Succeeded;
    }

    private static ICombatFrame Observe(SimulatedCombatWorld world)
    {
        var host = new FrameCaptureHost();
        new WorldFramePump(world, host).Run(100, 100, 1);
        return Assert.IsAssignableFrom<ICombatFrame>(host.Frame);
    }

    /// <summary>按调用方推进的亚帧时钟：接上执行回路，但预算由测试控制。</summary>
    private sealed class OwnerClock : ICombatRoutineClock
    {
        private long _elapsedMs;

        public void AdvanceMs(long deltaMs) => _elapsedMs += deltaMs;

        // **每次读都前进 1µs**：预算靠"读时钟"到期。恒定的时钟会让 `PlanDeadline` 永不过期，
        // 于是一次搜索会把整个状态空间跑完，而不是像生产那样在 800µs 处收手。
        public long ElapsedMicroseconds
        {
            get
            {
                _elapsedMs += 0;
                return (_elapsedMs * 1_000L) + _reads++;
            }
        }

        private long _reads;
    }

    // 只接一帧、不提交任何东西的观察面；必须声明两条 lane，否则调度器一帧都不问。
    private sealed class FrameCaptureHost : IRotationCallbackHost
    {
        private static readonly ResolverRegistration[] Registrations =
        [
            new(PolicyRotationHost.GcdKey, ResolverLane.Gcd),
            new(PolicyRotationHost.OgcdKey, ResolverLane.Ogcd),
        ];

        public ICombatFrame? Frame { get; private set; }

        public string Name => "first-intent-capture";

        public string Author => "AEAssist4";

        public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];

        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;

        public IReadOnlyList<PlanDefinition> Plans => [];

        public ActionCatalog ActionCatalog => BardActions.Catalog;

        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        {
            Frame ??= frame;
            return ResolverResult.NoDecision;
        }

        public PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation) =>
            PlanStepResult.Abort(PlanAbortReason.RequestRejected);

        public void Dispose() { }
    }
}
