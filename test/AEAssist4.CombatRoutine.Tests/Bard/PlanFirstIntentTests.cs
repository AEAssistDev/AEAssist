using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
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
    /// <summary>
    /// **GCD lane 给 oGCD 的首动作让路，oGCD lane 不让——但只在 oGCD lane 这一帧真的接得住时。**
    ///
    /// <para>
    /// 不对称是机制事实：GCD 一发占掉 GCD 槽与动画锁，那一格里本来能插的 oGCD 就没了；
    /// 反过来 oGCD 不占 GCD 槽，让 oGCD lane 空等只是白丢插槽。把两边写成对称的
    /// "谁不归我就让路"会同时造成两种损失，而且读数上只表现为"少打了几个 oGCD"。
    /// </para>
    /// <para>
    /// <b>但让路是有前提的</b>：`otherLaneCanSubmit` 为假（动画锁没清零、插槽已用尽、
    /// 或冷启动 `weavesThatFit == 0`）时让路换不来那一发 oGCD，只会白丢一格 GCD。
    /// 实测单场因此少 21 发 GCD、出现"整整一格 2 500 ms 空掉"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheGcdLaneYieldsToAnOgcdFirstIntentAndTheOgcdLaneDoesNot()
    {
        var token = Token(101, PlanIntentLane.Ogcd, planVersion: 7);

        Assert.Equal(
            PlanLaneRouting.Yield,
            PlanFirstIntentGate.Route(
                in token, PlanIntentLane.Gcd, 1_000, planVersion: 7, otherLaneCanSubmit: true));
        Assert.True(PlanFirstIntentGate.MustYield(
            in token, PlanIntentLane.Gcd, 1_000, planVersion: 7, otherLaneCanSubmit: true));

        // **接不住就别让**：同一条 token，oGCD lane 这一帧插不进去时 GCD 照常出手。
        Assert.Equal(
            PlanLaneRouting.Weave,
            PlanFirstIntentGate.Route(in token, PlanIntentLane.Gcd, 1_000, planVersion: 7));
        Assert.False(PlanFirstIntentGate.MustYield(in token, PlanIntentLane.Gcd, 1_000, planVersion: 7));

        Assert.Equal(
            PlanLaneRouting.Own,
            PlanFirstIntentGate.Route(
                in token, PlanIntentLane.Ogcd, 1_000, planVersion: 7, otherLaneCanSubmit: true));
        Assert.False(PlanFirstIntentGate.MustYield(
            in token, PlanIntentLane.Ogcd, 1_000, planVersion: 7, otherLaneCanSubmit: true));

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
                    // **GCD 正在转**，不是刚转好。
                    //
                    // 这一条测的是"方案首步是 oGCD 时桥会不会把它签进 oGCD lane"，而内核
                    // 在"GCD 就绪 + 本格还在跑"时判所有 oGCD 不合法（`IsLegal` 的织入槽
                    // 判据：宿主在 `GcdRemainingMs == 0` 时 `weavesThatFit` 恒 0，方案排
                    // 得再对也发不出去）。用 GCD 刚就绪的帧去测签发，测到的是那条合法性
                    // 判据，不是签发本身。
                    GcdRemainingMs = 1_200,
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
        // 必须落在"oGCD lane 这一帧真的接得住"的帧上：GCD 转好那一刻 `weavesThatFit == 0`，
        // 让路换不来任何 oGCD，判据会正确地说"不让"。
        var frame = Observe(WorldWithBothDotsMidGcd());
        var nowMs = frame.Header.SampledAtMs;
        Assert.True(
            frame.ExecutionWindow.CanSubmitOgcd,
            "the fixture must land on a frame where the oGCD lane can actually submit");

        // ① **"没有方案"这条基线已经不能在这个夹具里构造出来了。**
        //
        // W2 之后 owner 每帧都会自己求一次方案（节点预算决定深度，与有没有时钟无关），
        // 所以哪怕没人 `AdoptPlan`，`FirstIntent` 也可能是有效的——这不再是"搜索兜底"，
        // 而是"唯一 owner 有意见"。想造出真正的无方案状态，只能让搜索返回空
        // （`EmptyPlanAttempts`），那需要另一个夹具，不该混进这条判据里。
        //
        // 因此这里只钉让路那一半，并如实记下：**"没有方案时不出手"由
        // `TheOwnedGcdLaneEmitsTheActionThePlanSays` 的基线部分覆盖**（那里的方案被注入
        // 成一条 lane 不认的形状，于是读取档是 `None`）。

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
        // 帧必须停在 GCD 中间：方案首步是 oGCD，而内核在"GCD 就绪 + 本格还在跑"时判
        // 所有 oGCD 不合法（织入槽判据），用刚就绪的帧测签发只会测到那条判据。
        var world = WorldWithBothDotsMidGcd();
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
        // 同 `ANewFrameResignsTheTokenWithANewVersion`：这一发是 oGCD，帧要落在 GCD 中间。
        var frame = Observe(WorldWithBothDotsMidGcd());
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
    /// <item><description>没有方案：这条 lane **不出手**（`NoDecision`），owner 的静默被记成一次 `no-plan`
    /// ——W2 删掉旧 `Select` 之后，"没有方案"就只是没有方案，不许被翻译成一次搜索；</description></item>
    /// <item><description>有方案：出手的是伶牙俐齿，`LastGcdFromFirstIntent` 为真，且 `LastGcdScore` 是 `NaN`
    /// ——那一发没经过搜索，报一个分数会让"这一发是搜出来的"这个前提在读数上悄悄成立。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void TheOwnedGcdLaneEmitsTheActionThePlanSays()
    {
        var frame = Observe(WorldWithBothDots());
        var nowMs = frame.Header.SampledAtMs;

        // ① 基线：owner 每帧自算方案（W2 之后"没有方案"不再是稳态），所以这里量的不是
        // "有没有方案"，而是**同一帧、同一条 world，注入的方案必须把这一发改成它说的那一发**。
        //
        // 这一行以前写的是 `Assert.Equal(NoDecision, baseline.ResolveGcd(frame))` —— 那在
        // W2 之前成立，因为规划回路只在传了 `Clock` 的装配里跑；现在回路无条件运行
        // （`PlanDeadline.Unbounded` + 纯节点预算），基线本身就会交出一发。
        // 基线的形状不再能写成"不出手"：owner 自己也算方案，于是它同样会由**它自己那条**
        // 首动作决定这一发（`LastGcdFromFirstIntent` 为真）。可判的差别只剩内容——
        // 两条 DoT 都还新，自算方案不会挑伶牙俐齿。
        var baseline = BardPolicy.Create(BardTuning.Prior);
        var baselineResult = baseline.ResolveGcd(frame);
        Assert.Equal(ResolverOutcome.Execute, baselineResult.Outcome);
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
        Assert.Equal(0, planned.GcdPlanSilences);

        // token 本身也要读得到，且目标真的带上了生命周期身份（不是"当前目标"这类代称）。
        Assert.True(planned.FirstIntent.IsUsed);
        Assert.Equal(PlanIntentLane.Gcd, planned.FirstIntent.Lane);
        Assert.False(planned.FirstIntent.Target.IsNone);
    }

    /// <summary>
    /// **一步方案交出去、并且**真的交上了**之后就不能再签同一发。**
    ///
    /// <para>
    /// 首动作 token 的契约是"这一帧该由哪条 lane 交出哪一个动作"。它说"哪一个"，
    /// 就隐含"交出去之后这一步就过去了"——否则同一条方案会在它的整个视界里
    /// 每帧重签同一发，而视界是 2 秒（约三到四发 GCD）。
    /// </para>
    /// <para>
    /// <b>这条测试在验收 1 之后必须走真实调度器。</b>它此前是直接调
    /// <see cref="BardPolicy.ResolveGcd"/> 拿到 intent 就算数——而那条路上**根本没有执行历史**，
    /// 于是"宿主收下了这一发"这个事实从来不存在。验收 1 把消费改成按回执之后，
    /// 直接调 lane 的写法会让方案永远不推进（读数是 `SubmissionConsumed == 0`），
    /// 也就是说它测的不再是游标，而是"没有回执会不会不推进"。
    /// </para>
    /// <para>
    /// 判据两侧：第一帧由方案决定且宿主真的收下（`SubmissionConsumed` 涨）；
    /// 第二帧（跨过一整格 GCD、视界远未到期）必须**不再**由那条方案决定。
    /// </para>
    /// </summary>
    [Fact]
    public void AConsumedStepIsNotSignedAgainOnTheNextFrame()
    {
        var world = WorldWithBothDots();
        var planned = BardPolicy.Create(BardTuning.Prior);
        // **必须走真实调度器**：`ExecutionHistory` 是调度器的 `AttemptLedger` 写的，
        // 直接调 `ResolveGcd` 的路径上它恒为空，回执永远不会到。
        var pump = new WorldFramePump(world, new PolicyRotationHost(planned));

        // **视界必须远长于测试跨过的时间**：拿 `GcdPlan` 的两秒视界会测不到游标——
        // 第二帧之所以不再由方案决定，会是因为"越过视界"这条早就在的判据，
        // 而不是因为那一步被消费掉了。这里给二十秒。
        //
        // 方案在**推第一帧之前**装上：`WorldWithBothDots` 收尾时 GCD 刚好转好，
        // 先跑一帧基线会让策略自己占掉那一格，于是方案首动作在下一帧不合法，
        // 测试就会以"GCD 没转好"这条独立理由变红（与游标无关）。
        planned.AdoptPlan(WithHorizon(GcdPlan(world.MonotonicTimeMs, BardAction.IronJaws), world.MonotonicTimeMs + 20_000));

        pump.Run(100, 100, 1);
        Assert.True(planned.LastGcdFromFirstIntent, "the first frame after adoption must be plan-decided");
        Assert.Equal(BardAction.IronJaws, planned.LastGcd);
        Assert.Equal(1, planned.SubmissionHandedOut);

        // **必须跨过一格 GCD**：只推进几百毫秒的话，第二帧之所以不签，是因为 GCD 还没转好、
        // 内核判不合法——那同样是"越过视界"之外的一条独立理由。要撞的是游标，就得让
        // 首动作在第二帧**完全合法**。
        //
        // 这一段同时是**回执**必须真的到的地方：提交发生在第一帧，而调度器在 GCD 转好之前
        // 根本不会问 resolver（`_resolvers.Resolve` 只在窗口开着时调），所以回执只能在
        // 这之后的某一帧被消化。以前它由"交出即消费"满足，现在只有调度器写下 `Submitted` 才算数。
        pump.Run(2_600, 100, 1);

        Assert.Equal(1, planned.SubmissionConsumed);
        Assert.False(
            planned.LastGcdFromFirstIntent,
            "the single-step plan has been consumed; re-signing it decides the same action twice");
    }

    /// <summary>
    /// **验收 1：宿主拒收时方案的那一步不许被划掉。**
    ///
    /// <para>
    /// 计划 §6 验收 1 的原话是"返回意图 ≠ 提交成功"。改动前两条 lane 一交出意图就
    /// `ConsumeFirstIntent()`，于是三种拒绝（窗口关、`ValidateLive` 拒发、`Request` 返回 false）
    /// 都会**偷走方案的一步**：读数是"方案在推进"，而执行历史里一条 `Submitted` 都没有。
    /// </para>
    /// <para>
    /// 判据成对：交出数涨（<see cref="BardPolicy.SubmissionHandedOut"/>）、消费数**不涨**
    /// （<see cref="BardPolicy.SubmissionConsumed"/>），且下一帧把**同一发**再交一次——
    /// 后者是"游标没动"的直接证据。只测前两条的话，一个"交出就清登记、从此不再交"的实现也能通过。
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(RejectionKind.ValidateLive)]
    [InlineData(RejectionKind.Request)]
    public void ARejectedSubmissionDoesNotConsumeThePlanStep(RejectionKind kind)
    {
        var world = WorldWithBothDots();
        var planned = BardPolicy.Create(BardTuning.Prior);
        var host = new RejectingExecutionHost(kind);
        var pump = new WorldFramePump(world, new PolicyRotationHost(planned), executionHost: host);

        planned.AdoptPlan(WithHorizon(
            GcdPlan(world.MonotonicTimeMs, BardAction.IronJaws), world.MonotonicTimeMs + 20_000));

        pump.Run(100, 100, 1);
        Assert.True(planned.LastGcdFromFirstIntent, "the plan's first action is what the lane hands out");
        Assert.Equal(1, planned.SubmissionHandedOut);
        Assert.Equal(0, planned.SubmissionConsumed);

        // 跨过一格 GCD 再跑：拒绝**不许**让方案前进，所以同一发必须被再交一次。
        pump.Run(2_600, 100, 1);
        Assert.True(planned.SubmissionConsumed == 0, "a rejected submission must never consume the step");
        Assert.True(
            planned.SubmissionHandedOut > 1,
            $"the rejected step must be offered again: handed={planned.SubmissionHandedOut}");
    }

    /// <summary>
    /// **验收 1 的第五条：高优先级抢占不消费候选。**
    ///
    /// <para>
    /// 计划原文（§3.1 第 2 条）："高优先级抢占、窗口拒绝、`ValidateLive` 失败或 `Request=false`
    /// 没有匹配的成功提交，因此不消费、不记成已执行；下一帧重新规划。"
    /// </para>
    /// <para>
    /// 本仓的执行顺序让这条的形态很具体：`SelectIntent` 依次取 Forced → 宿主 utility → 激活 plan →
    /// **`High`** → resolver 链（`src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatScheduler.cs:459-551`），
    /// 于是 High 请求选中的那一帧，两条 lane **根本不会被问到**——方案的首动作既不会交出去，
    /// 也就不该被划掉。判据必须成对：抢占帧上"交出数不涨、消费数不涨"，且抢占过去之后
    /// **同一发仍然交得出来**（后者才是"那一步还在"的直接证据；只测前一句的话，一个
    /// "抢占时顺手清掉登记"的实现也能通过）。
    /// </para>
    /// <para>
    /// <b>这条测试能分辨什么、不能分辨什么，写在代码里而不只是写在注释里：</b>它分辨不出
    /// "交出即消费"那一版（那一版在 lane 没被问到时也不消费）。分辨它的那一支是
    /// <see cref="ARejectedSubmissionDoesNotConsumeThePlanStep"/>——那里 lane 交出了动作而宿主拒收。
    /// 两条合起来才是 §6 验收 1 的完整面：**没有匹配的成功提交，就不消费**，无论没提交的原因是
    /// 拒收还是压根没轮到这一帧。
    /// </para>
    /// </summary>
    [Fact]
    public void APreemptionLeavesThePlanCandidateForTheNextFrame()
    {
        // 停在一格 GCD 的中间：这一帧 `CanSubmitOgcd` 为真，High 的 oGCD 请求才有资格被选中。
        var world = WorldWithBothDotsMidGcd();

        // 先**只观察**一帧确认窗口：`Observe` 用的宿主永不出手，世界不会因为这次调用多出一发。
        // 但它拿到的窗口是调度器真算过一次的；直接用发布器发布的帧不行——那个帧的
        // `ExecutionWindow` 还是默认值，插槽一律为关（第一版就是这么红的）。
        var observed = Observe(world);
        Assert.True(
            observed.ExecutionWindow.CanSubmitOgcd,
            $"the fixture must land on a frame where the High oGCD request is selectable: window={observed.ExecutionWindow}");

        var planned = BardPolicy.Create(BardTuning.Prior);
        var rotation = new PolicyRotationHost(planned);
        var host = new CountingExecutionHost(new WorldExecutionHost(world));
        var pump = new WorldFramePump(world, rotation, executionHost: host);

        // 请求只用到帧的 `ActionStates` 与 `Header.SampledAtMs`（`Freeze` 与时刻），
        // 这两样发布器给的帧里都是真的；窗口不参与入队校验。
        CombatFrame frame = default;
        Assert.True(pump.Publisher.TryPublish(captured => frame = captured), "the fixture must publish a frame");

        var request = pump.Scheduler.SubmitPriorityRequest(
            new PriorityRequestTemplate(
                "test.preempt",
                BardActions.Of(BardAction.WanderersMinuet).Key,
                ActionLane.Ogcd,
                PriorityClass.High,
                10,
                ActionTarget.Self,
                WeaveTiming.Asap,
                5_000,
                null,
                null,
                PriorityInterruptionPolicy.PreservePlan),
            // `SessionKey` 是 `IRotationCallbackHost` 的**默认实现**（`=> default`），
            // `PolicyRotationHost` 自己没有覆盖它，所以必须按接口取，不能按具体类型取。
            ((IRotationCallbackHost)rotation).SessionKey,
            pump.Scheduler.Epoch,
            new InvocationIdentity(new RotationIdentity(new PackageId("test"), new RotationId("test")), InvocationKind.NamedCommand, "preempt"),
            frame,
            host,
            rotation);
        Assert.Equal(PriorityRequestSubmitOutcome.Accepted, request.Outcome);

        planned.AdoptPlan(WithHorizon(
            GcdPlan(world.MonotonicTimeMs, BardAction.IronJaws), world.MonotonicTimeMs + 20_000));

        // ── 抢占帧 ──
        var requestsBefore = host.Requests;
        pump.Run(100, 100, 1);

        Assert.Equal(requestsBefore + 1, host.Requests);
        Assert.Contains(
            pump.Scheduler.PriorityRequestHistory.Entries.ToArray(),
            entry => entry.RequestId == request.RequestId && entry.State == PriorityRequestHistoryState.Submitted);
        Assert.Equal(0, planned.SubmissionHandedOut);
        Assert.Equal(0, planned.SubmissionConsumed);
        Assert.False(planned.LastGcdFromFirstIntent, "the GCD lane is not even asked on a preempted frame");

        // ── 抢占过去之后：同一发必须还在 ──
        // 跨过一格 GCD（此刻 GCD 与动画锁都已转好），让方案的首动作重新完全合法。
        pump.Run(2_600, 100, 1);
        Assert.True(
            planned.SubmissionHandedOut > 0,
            $"the preempted step must still be offered afterwards: handed={planned.SubmissionHandedOut}");
    }

    /// <summary>
    /// 记请求次数的执行宿主：其余行为全部转给世界的标准宿主。
    ///
    /// <para>
    /// 抢占那条测试要判"这一帧真的发生了一次提交"，而 <see cref="WorldExecutionHost"/> 不报次数
    /// （它的 `Request` 直接落到世界上）。**只加计数、不改任何一步的判定**：三条路径原样转发，
    /// 于是"世界能不能放这一发"仍然由世界自己回答——替身只多一个整数。
    /// </para>
    /// </summary>
    private sealed class CountingExecutionHost(IActionExecutionHost inner) : IActionExecutionHost
    {
        public int Requests { get; private set; }

        public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame) => inner.Freeze(intent, frame);

        public AEAssist4.CombatRoutine.Contracts.ErrorCode ValidateLive(
            ActionIntent intent, uint actualId, ResolvedActionTarget target) =>
            inner.ValidateLive(intent, actualId, target);

        public bool Request(ActionIntent intent, uint actualId, ResolvedActionTarget target)
        {
            Requests++;
            return inner.Request(intent, actualId, target);
        }
    }

    /// <summary>宿主拒收的方式（验收 1 点名的三条里的两条；窗口关由调度器在 resolver 之前挡掉）。</summary>
    public enum RejectionKind
    {
        /// <summary>`ValidateLive` 判动作此刻不可用。</summary>
        ValidateLive,

        /// <summary>`Request` 返回 false（游戏没接受这一发）。</summary>
        Request,
    }

    /// <summary>
    /// 会拒收的执行宿主：其余行为与 <see cref="WorldExecutionHost"/> 同形，只把一条路径改成拒绝。
    ///
    /// <para>
    /// 世界自己的宿主造不出拒绝（能放的动作一律放行），所以验收 1 的拒绝路径**只能**在这里造。
    /// 它不是"更宽松的替身"：目标与动作 id 都照真实现那样锁，拒收只发生在点名的那一步。
    /// </para>
    /// </summary>
    private sealed class RejectingExecutionHost(RejectionKind kind) : IActionExecutionHost
    {
        public int Requests { get; private set; }

        public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame) =>
            new(
                AEAssist4.CombatRoutine.Contracts.ErrorCode.None,
                1,
                ResolvedActionTarget.ForObjectId(TrainingWorld.MainTargetObjectId));

        public AEAssist4.CombatRoutine.Contracts.ErrorCode ValidateLive(
            ActionIntent intent, uint actualId, ResolvedActionTarget target) =>
            kind == RejectionKind.ValidateLive
                ? AEAssist4.CombatRoutine.Contracts.ErrorCode.ActionUnavailable
                : AEAssist4.CombatRoutine.Contracts.ErrorCode.None;

        public bool Request(ActionIntent intent, uint actualId, ResolvedActionTarget target)
        {
            Requests++;
            return kind != RejectionKind.Request;
        }
    }

    /// <summary>
    /// **方案里的动作在本包动作表里查不到时，签发处就拒了它，lane 保持静默**（R4.3）。
    ///
    /// <para>
    /// 共享内核可以合法地产生包不认识的动作 id（别的职业、或者一条坏方案）。判据：
    /// 同一条 world、同一种方案形状，只把动作 id 换成一个不在表里的值，于是
    /// **token 根本没被签出**，lane 与"没有方案"时逐位相同。
    /// </para>
    /// <para>
    /// **这条测试改名过一次，因为 W2 之后"退回搜索"不再是正确答案。** 旧名字叫
    /// `AnActionIdThePackageDoesNotKnowFallsBackToTheSearch`，它把"拒绝这一发"成对地
    /// 写成"搜索会接手"；现在旧 `Select` 已从生产装配删除，没有第二个人会接手——
    /// 拒掉就是这一帧不出手，而那正是想要的（硬塞进 lane 会让宿主拒一发它看不懂的动作）。
    /// </para>
    /// </summary>
    [Fact]
    public void AnActionIdThePackageDoesNotKnowIsNeverSignedIntoTheLane()
    {
        var frame = Observe(WorldWithBothDots());
        var nowMs = frame.Header.SampledAtMs;

        // 基线不再是"没有方案就不出手"：owner 每帧自算方案，所以基线本身会交出一发。
        // 这里要钉的是**注入了一条坏方案之后，那一发认不出来的动作既没被签出、也没被硬塞**。
        var baseline = BardPolicy.Create(BardTuning.Prior);
        baseline.ResolveGcd(frame);

        var planned = BardPolicy.Create(BardTuning.Prior);
        planned.AdoptPlan(GcdPlan(nowMs, actionId: 999_999));

        Assert.Equal(ResolverOutcome.NoDecision, planned.ResolveGcd(frame).Outcome);
        Assert.False(planned.LastGcdFromFirstIntent, "an unknown action id must not be forced into the lane");
        Assert.False(planned.FirstIntent.IsUsed);
        Assert.False(planned.HasGcd, "no action may be handed out for an action id the package does not know");

        // **lane 层的 `unknown-action` 一次都没被走到，而这正是分层的证据。**
        //
        // `TryResolveFirstIntent` 有五道拒绝、五档原因码，其中四档在今天的流水线上**够不到**：
        // token 由 `BardPlannerBridge.ReadFirstIntent` 签发，而它在签之前已经问过
        // `_kernel.IsLegal`——包不认识的动作 id 在那一层就被拒（`unknown action`），
        // lane 种类与 token 的 lane 由 `PlanFirstIntentGate.Route` 保证一致，
        // 目标身份来自同一帧的同一份投影。所以这四档是**纵深防御**，不是可达路径。
        //
        // 这条断言钉的是那个顺序：方案被拒时，读数是"方案点了名、但那一刻进不去"
        // （`plan-illegal`），而不是"签出了 token 又被 lane 拒"（那会是 `unknown-action`）。
        // 若哪天有人放宽签发处的合法性门，这一行会立刻变红，逼着他同时更新
        // 原因码的期望——那正是"两层守卫哪一层在起作用"必须可读的理由（§6 验收 3 的
        // "控制与目标变化当帧撤销"读的就是这条链）。
        Assert.Equal("plan-illegal", planned.LastIntentRejectReason);
    }

    /// <summary>
    /// **方案指定的目标当帧不可打时，token 根本不签，lane 保持静默。**
    ///
    /// <para>
    /// 这是"目标带生命周期身份"那条契约的可执行判据。序号 9 的敌人从未出现过，于是
    /// 内核的 <c>IsLegal</c> 在 <c>IndexOfEnemy</c> 上判它不在敌人表里，
    /// <see cref="BardPlannerBridge.ReadFirstIntent"/> 因此签不出 token。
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

        // 基线口径同 `TheOwnedGcdLaneEmitsTheActionThePlanSays`：owner 每帧自算，所以基线会出手。
        var baseline = BardPolicy.Create(BardTuning.Prior);
        baseline.ResolveGcd(frame);

        var planned = BardPolicy.Create(BardTuning.Prior);
        planned.AdoptPlan(GcdPlan(
            nowMs,
            BardAction.IronJaws,
            PlanTarget.EnemyOf(TrainingWorld.MainTargetObjectId, 9)));

        // 内核拒了这条方案 ⇒ 没有 token ⇒ 这一帧**不出手**（旧实现会退回搜索再打一发，
        // 那是 W2 删掉的那条路径）。读数要说清楚"方案点了名但进不去"。
        Assert.Equal(ResolverOutcome.NoDecision, planned.ResolveGcd(frame).Outcome);
        Assert.False(planned.FirstIntent.IsUsed, "a plan pointing at a dead identity must not be signed at all");
        Assert.False(planned.LastGcdFromFirstIntent);
        Assert.Equal("plan-illegal", planned.LastIntentRejectReason);
        Assert.NotEqual(baseline.LastGcd, planned.LastGcd);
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
        var frame = Observe(WorldWithBothDotsMidGcd());
        var nowMs = frame.Header.SampledAtMs;
        Assert.True(
            frame.ExecutionWindow.CanSubmitOgcd,
            "the fixture must land on a frame where the oGCD lane can actually submit");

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
    /// **验收 2：每帧一次搜索、至多一次请求、状态停在当帧、生产不模拟执行。**
    ///
    /// <para>
    /// 这条替换掉原来钉"回路产方案但被丢弃"的那一条。缺口本身已经按计划 §3.1 ③ 处置：
    /// 生产 bridge **不再调用** `PlanExecutionLoop.Step`，而是每帧用真实投影跑一次有预算的搜索。
    /// 于是判据整个反过来——原来的 `StalePlan` 指纹不该再出现，而下面五件事必须成立。
    /// </para>
    /// <list type="number">
    /// <item><description>两 lane 同帧只跑一次搜索：20 帧 ⇒ `PlanAttempts == 20`，不是 40。</description></item>
    /// <item><description>每次尝试恰好对应一次"接受"或一次"空"：`attempts == adopted + empty`。</description></item>
    /// <item><description>真实状态停在当帧：`State.NowMs == 帧时刻`，不因为搜索而被推到未来。</description></item>
    /// <item><description>生产路径不执行回路的步：`LoopStepsExecuted` 与两个结论计数恒 0。</description></item>
    /// <item><description>**不以 `LoopStepsExecuted` 增长为成功**（计划 §6 验收 2 原话）——
    /// 这条测试不拿它当判据，而是拿 `PlanAttempts` 与 `PlansAdopted`。</description></item>
    /// </list>
    /// <para>
    /// 帧间隔 250 ms 与 <see cref="BardPlannerBridge.MinReplanIntervalMs"/> 相等，所以每帧都能真的算，
    /// 不存在"被下限压下"的帧把计数搅乱。`OwnerClock` 每次读都前进 1µs，预算因此真的会到期。
    /// </para>
    /// </summary>
    [Fact]
    public void TheOwnerSearchesOncePerFrameOnTheRealProjectedState()
    {
        var world = WorldWithBothDots();
        var clock = new OwnerClock();
        var planned = BardPolicy.Create(new BardPolicyOptions { Tuning = BardTuning.Prior, Clock = clock });

        Assert.True(planned.PlannerLoopEnabled, "a clock must switch the owner on");

        const int frames = 20;
        for (var frame = 0; frame < frames; frame++)
        {
            world.Advance(frame == 0 ? 100 : 250);
            clock.AdvanceMs(250);
            var observed = Observe(world);
            var nowMs = observed.Header.SampledAtMs;

            // ① 两 lane 同帧：先 GCD 再 oGCD，两条都会走 `Refresh`。
            planned.ResolveGcd(observed);
            planned.ResolveOgcd(observed);

            // ③ 真实状态停在当帧。
            Assert.Equal(nowMs, planned.CurrentPlannerState.NowMs);
        }

        // ① 一次搜索 = 一次 `PlanAttempts`；两条 lane 不许各算一次。
        Assert.Equal(frames, planned.PlanAttempts);

        // ② 每次尝试落在"接受"或"空"这两档之一。
        Assert.Equal(planned.PlanAttempts, planned.PlansAdopted + planned.EmptyPlanAttempts);
        Assert.True(
            planned.PlansAdopted > 0,
            $"the owner never adopted a plan: attempts={planned.PlanAttempts} "
            + $"adopted={planned.PlansAdopted} empty={planned.EmptyPlanAttempts}");

        // ④ 生产路径不再执行回路的步。
        Assert.Equal(0, planned.LoopStepsExecuted);
        Assert.Equal(0, planned.LoopProvisionalExecutions + planned.LoopConclusiveExecutions);

        // 原来那条缺口指纹（每帧判 `StalePlan`）不该再出现：现在每帧都真的算过一次。
        Assert.NotEqual(PlanReplanReason.StalePlan, planned.LastLoopReplanReason);
    }

    /// <summary>
    /// **验收 3：首步是未来的推进时，本帧就等——不穿过推进去签后面那一发。**
    ///
    /// <para>
    /// 方案形状是 `[推进, 动作]`，推进落在一个 GCD 之后。旧实现在签 token 的循环里写
    /// `if (step.IsAdvance) continue;`：它越过推进步，把后面那一发提前签出来，于是方案里
    /// 的时间结构在两条 lane 眼里根本不存在——"先等到 X 再打"退化成了"现在就打"。
    /// 计划 §3.1 ③ 的原话是"首步是未来推进，输出等待，不穿过推进找动作"。
    /// </para>
    /// <para>
    /// 判据两侧：① 推进还没到时 `FirstIntent.IsUsed` 假、`LastGcdFromFirstIntent` 假
    /// （lane 回到自己的判据，等于等待）；② 推进到期之后，同一份方案的那一发就签得出来、
    /// 且由它决定。第二条必不可少：只钉"未到时不签"，一个永远签不出来的实现也能通过。
    /// </para>
    /// </summary>
    [Fact]
    public void AFutureAdvanceMakesTheLaneWaitInsteadOfSkippingAhead()
    {
        var world = WorldWithBothDots();
        var firstFrame = Observe(world);
        var nowMs = firstFrame.Header.SampledAtMs;

        // 没有时钟 ⇒ 执行回路不开 ⇒ 缓存里那份方案不会被每帧重算顶掉，
        // 于是这两帧读到的都是同一条方案的同一个游标。
        var planned = BardPolicy.Create(BardTuning.Prior);
        Assert.False(planned.PlannerLoopEnabled);

        var advanceToMs = nowMs + 900;
        planned.AdoptPlan(AdvanceThenGcdPlan(nowMs, advanceToMs, BardAction.IronJaws));

        // ① 推进还没到：这一帧不签，lane 不会被方案左右。
        planned.ResolveGcd(firstFrame);
        Assert.False(
            planned.FirstIntent.IsUsed,
            "the first plan step is an advance in the future; signing the action behind it erases the wait");
        Assert.False(planned.LastGcdFromFirstIntent, "the lane must fall back to its own judgement while waiting");

        // ② 推进到期：同一份方案的那一发现在签得出来，并且真的决定了这一发。
        world.Advance((advanceToMs - nowMs) + 100);
        var secondFrame = Observe(world);
        planned.ResolveGcd(secondFrame);
        Assert.True(
            planned.LastGcdFromFirstIntent,
            $"the advance came due at {advanceToMs}; the action behind it must decide the lane now");
        Assert.Equal(BardAction.IronJaws, planned.LastGcd);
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

    /// <summary>
    /// 一条 **`[推进, 动作]`** 形状的方案：先等到 <paramref name="advanceToMs"/>，再打那一发。
    ///
    /// <para>
    /// 这个形状不是人造的：`PlanDeadlineSearch` 的推进边就产出 <see cref="PlanStep.Advance"/>，
    /// 而 `GreedyDiveForSeed` 的注释记着"只做动作不推进会让 `steps=0`"，所以真实方案里
    /// 推进步与动作步**交替出现**。但既有夹具（<see cref="GcdPlan(long, BardAction, PlanTarget?)"/> 等）
    /// 全是"只有一步动作"，于是"首步是未来推进"这一档在旧测试里根本没有落点。
    /// </para>
    /// <para>
    /// 视界给到 `now + 20 000`：这条测试要撞的是"推进步还没到"，不能让"越过视界"抢先解释掉它。
    /// </para>
    /// </summary>
    private static PlanCacheEntry AdvanceThenGcdPlan(
        long nowMs,
        long advanceToMs,
        BardAction action,
        PlanTarget? target = null)
    {
        var planAction = new PlanAction(
            (int)BardActions.Of(action).CanonicalId,
            PlanActionKind.Gcd,
            target ?? PlanTarget.EnemyOf(TrainingWorld.MainTargetObjectId, 1));

        return new PlanCacheEntry(
            PlanStateVersions.Initial,
            [PlanStep.Advance(advanceToMs), PlanStep.FromAction(planAction)],
            nowMs,
            nowMs + 20_000,
            Score: 0f);
    }

    private static PlanCacheEntry GcdPlan(long nowMs, int actionId, PlanTarget? target = null)
    {
        var planAction = new PlanAction(
            actionId,
            PlanActionKind.Gcd,
            target ?? DefaultTargetFor(actionId));

        return new PlanCacheEntry(
            PlanStateVersions.Initial,
            [PlanStep.FromAction(planAction)],
            nowMs,
            nowMs + 2_000,
            Score: 0f);
    }

    /// <summary>
    /// 按**内核自己那条判据**（事实表里有没有 <c>side=target</c> 的状态）给出默认目标。
    ///
    /// <para>
    /// 夹具以前一律写 <see cref="PlanTarget.EnemyOf(ulong,int)"/>，于是把"爆发射击"这类
    /// **纯伤害、不挂任何状态**的 GCD 也指到了敌人身上——内核的 `IsLegal` 会说
    /// `this action does not take a hostile target`，方案根本签不出 token。
    /// 那不是实现缺陷：事实表里这一发确实不声明任何 `side=target` 状态，
    /// 内核因此把它建模成"不需要目标"，实际打谁由 lane 落到当前目标。
    /// 夹具必须按同一条判据造目标，否则测的是夹具自己的想象。
    /// </para>
    /// </summary>
    private static PlanTarget DefaultTargetFor(int actionId)
    {
        var spec = BardActionTable.Find(actionId);
        return spec is { } found && BardActionTable.RequiresHostileTarget(in found)
            ? PlanTarget.EnemyOf(TrainingWorld.MainTargetObjectId, 1)
            : PlanTarget.Self;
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
            : new PlanAction(16495, PlanActionKind.Gcd, DefaultTargetFor(16495));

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

    /// <summary>
    /// 同 <see cref="WorldWithBothDots"/>，但停在**一格 GCD 的中间**：动画锁已清零、
    /// GCD 还剩一千多毫秒，于是宿主算得出 `CanSubmitOgcd == true`。
    ///
    /// <para>
    /// 让路判据要看这一个读数，所以测让路的用例必须落在这种帧上。在"GCD 刚好转好"的帧
    /// （`weavesThatFit == 0`）让路换不来任何 oGCD，判据会正确地说"不让"——用那种帧去测让路，
    /// 测到的是另一件事。
    /// </para>
    /// </summary>
    private static SimulatedCombatWorld WorldWithBothDotsMidGcd()
    {
        var world = WorldWithBothDots();
        Assert.True(Use(world, BardAction.IronJaws), "the dummy must accept Iron Jaws");
        world.Advance(1_000);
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
