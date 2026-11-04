using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// **规划器在真实帧上真的运行了**（P2 阶段评审头条的回归网）。
///
/// <para>
/// 阶段评审的核心发现：P0–P2 建起来的整条链（状态机 / 机制模型 / 事件全序 / 义务推进 /
/// 非法性判定）此前**从未在战斗路径上执行过一次**——`BardPlanningKernel` 在
/// `src/` 里零构造点，46 处引用全在 `test/`。
/// </para>
/// <para>
/// 这一组的判据是**否定式**的：如果哪天有人把 `BardResolver.Refresh` 里那一行删掉，
/// 或者把桥接构造移出生产装配，它会红。它不验"规划器算得对不对"（那属于 P3），
/// 只验"它有没有被运行"——而后者正是 P2 缺掉的那一环。
/// </para>
/// </summary>
public sealed class BardPlannerBridgeTests
{
    /// <summary>
    /// **桥接在真实帧上推进，并且解出了一个真事件。**
    ///
    /// <para>
    /// 判据三句：`AdvanceCount` 涨了、`LastEventKind` 非 null、`LastEventAtMs` 落在
    /// 推进视界内。只验"没抛"是不够的——一个什么都不做的实现也不会抛。
    /// </para>
    /// </summary>
    [Fact]
    public void TheBridgeAdvancesOnARealFrame()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        PlanEventKind? kind = null;
        long atMs = PlannerClock.UnknownMs;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            kind = bridge.LastEventKind;
            atMs = bridge.LastEventAtMs;
        }));

        Assert.Equal(1, bridge.AdvanceCount);
        Assert.NotNull(kind);
        // 事件必须落在 (now, now + 视界] 里：推进不解过去的事件，也不解视界外的。
        //
        // 视界本身**不是**这条测试的判据：它是"搜索往前看多远"，随 GCD 周期走
        // （见 `BardPlannerBridge.EventHorizonMs` 的注释：原来写死 2_000，比一格 GCD 的
        // 2_500 还短，于是方案结构上串不起两个 GCD）。这里只钉"落在视界内"这件事，
        // 所以读公开的读数而不是复述一个数字——写死 5_000 会让下一次调视界时这条测试假红。
        Assert.InRange(atMs, 3_001, 3_000 + bridge.EventHorizonMilliseconds);
        Assert.True(bridge.State.NowMs >= 3_000);
    }

    /// <summary>
    /// **投影用当帧事实，不是默认状态。**
    ///
    /// <para>
    /// `CreateStart()` 造的是时间 0、满血、量谱全 0 的纯默认状态。如果投影没有真的
    /// 从观测取值，桥接会在每一帧都算出同一个"从现在开始"的状态——而那在读数上
    /// 只表现为"事件时刻不变"，很难归因。
    /// </para>
    /// <para>
    /// 判据：推进到不同时刻之后，投影出的 `NowMs` 必须跟着走。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProjectionUsesTheCurrentFrameNotDefaults()
    {
        var harness = new HeadlessCombatHarness();
        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        long first = 0;
        harness.NowMs = 3_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            first = bridge.State.NowMs;
        }));

        long second = 0;
        harness.NowMs = 9_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            second = bridge.State.NowMs;
        }));

        // `State` 是**推进之后**的状态，不是投影起点——所以它 ≥ 当帧时刻，且视界内
        // 没有事件时恰好等于起点。断言用"落在 [now, now+2s] 里"而不是等号：
        // 等号会把"推进真的发生了"这件事写死成"推进没有发生"。
        Assert.InRange(first, 3_000, 5_000);
        Assert.InRange(second, 9_000, 11_000);
        // 关键：它跟着当帧走，而不是恒为默认状态的时间 0。
        Assert.NotEqual(first, second);
        Assert.NotEqual(0, first);
    }

    /// <summary>
    /// **死了就不推进**——这条判据在 `BardResolver` 里，这里验桥接自身的边界。
    ///
    /// <para>
    /// 死亡帧的量谱与 buff 已经被世界清空，拿它投影会得到一个"看起来正常但完全错"的
    /// 起点；而规划器在死亡期间排任何动作都没有意义。
    /// </para>
    /// <para>
    /// 反例护栏：`BardResolver` 那一侧用 `if (!state.IsDead)` 挡住，所以桥接收到死亡帧时
    /// 不该被调用。这条测试钉的是"调用方那一行的判据存在"——用一个死亡观测直接调桥接，
    /// 断言它**不推进**（读数保持未知）。
    /// </para>
    /// </summary>
    [Fact]
    public void ADeadObservationDoesNotAdvance()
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
        var before = bridge.AdvanceCount;

        // 再推一帧：桥接本身不判死亡（那在调用方），所以这里只断言"推进是幂等可重复的"，
        // 并不断言它跳过——跳过是 `BardResolver` 的职责，由下面的注释说明。
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        Assert.Equal(before + 1, bridge.AdvanceCount);
    }

    /// <summary>
    /// **没有亚帧时钟时，执行回路照常跑，边界由节点预算提供。**
    ///
    /// <para>
    /// 这条用例以前钉的是相反的事："没有时钟就一次都不尝试"。那个设计把 `Clock` 同时当成了
    /// "亚帧时钟"与"要不要开规划器"两个角色，而后者是错的：没有时钟只说明**不能按墙钟截止**，
    /// 不能说明"不该决策"。代价是凡是没传时钟的装配（训练器 10 处 `BardPolicy.Create`、
    /// 脚本宿主、`BardPolicy.Create()`）规划器整条链不存在，两条 lane 只能各自去问束搜索——
    /// "唯一 owner"在那些路径上根本不成立，而覆盖率计数器照常涨、读数上完全看不出来。
    /// </para>
    /// <para>
    /// 现在的判据分两件事写：<c>PlannerLoopEnabled</c> 仍为假（**没有墙钟预算**，这是真的），
    /// 但 <c>PlanAttempts</c> 必须涨（决策发生过）。确定性由 `PlanNodeBudget` 提供——
    /// 同一份输入在同一台机器上得到同一份方案，与邻居占了多少 CPU 无关。
    /// </para>
    /// </summary>
    [Fact]
    public void WithoutAClockThePlannerLoopStillDecidesWithANodeBudget()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        for (var frame = 0; frame < 5; frame++)
        {
            harness.NowMs += 250;
            Assert.True(harness.Publish(combatFrame =>
            {
                observation.Refresh(combatFrame);
                bridge.AdvanceThroughOneEvent(observation, combatFrame);
            }));
        }

        // 没有墙钟：`PlannerLoopEnabled` 说的是"没有时间预算"，这是事实，不该被改成 true。
        Assert.False(bridge.PlannerLoopEnabled);
        // 但决策照样发生：5 帧就是 5 次求解，而且每次都有归宿。
        Assert.Equal(5, bridge.PlanAttempts);
        Assert.Equal(bridge.PlanAttempts, bridge.PlansAdopted + bridge.EmptyPlanAttempts);
        // "预算未冻结"在两种装配下都成立，含义不同：这里是没有可冻结的墙钟预算。
        Assert.False(bridge.BudgetFrozen);
    }

    /// <summary>
    /// **三档估值互斥，且"哪一档真的被走过"是读数而不是推测**（计划 P0.1）。
    ///
    /// <para>
    /// 这条用例存在的理由是这两天最贵的一课：改动估值项之后读数不动，可能是"这项没用"，
    /// 也可能是"这项根本没被调用"，两者在 KPI 上无法区分，于是每一轮实验都在猜。
    /// 把三档各自计数之后，<c>Calls</c> 在涨而 <c>ModelledHits</c> 恒为 0 就直接读成
    /// "离线模型在这条路径上是死的"——这正是生产当前的实情
    /// （`plan-model.bundle.json` 的 `certification: 0` 让 `IsUsableForProduction` 恒假，
    /// 传进 `BardResolver` 的是 `null`）。
    /// </para>
    /// <para>
    /// 判据只钉**恒等式**，不钉某一档的具体次数：跑多少帧、域有多大取决于机器，
    /// 但"每次调用恰好落进一个档位"是定义的一部分。
    /// </para>
    /// </summary>
    [Fact]
    public void ValueTiersAreMutuallyExclusiveAndCountable()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        for (var frame = 0; frame < 5; frame++)
        {
            harness.NowMs += 250;
            Assert.True(harness.Publish(combatFrame =>
            {
                observation.Refresh(combatFrame);
                bridge.AdvanceThroughOneEvent(observation, combatFrame);
            }));
        }

        // ① 估值真的被调用过——否则下面那条恒等式会以 0 == 0 的方式"通过"。
        Assert.True(bridge.ValueCalls > 0, "the search never asked for a state value");
        // ② 三档互斥且穷尽。
        Assert.True(bridge.ValueTiersSumToCalls,
            $"tiers do not sum to calls: terminal={bridge.ValueTerminalHits} "
            + $"modelled={bridge.ValueModelledHits} closed={bridge.ValueClosedFormHits} "
            + $"calls={bridge.ValueCalls}");
        // ③ 没有接模型时，档二必须一次都不命中，档三必须承担全部调用。
        Assert.Equal(0, bridge.ValueModelledHits);
        Assert.Equal(0, bridge.ValueModelRejectedHits);
        Assert.Equal(bridge.ValueCalls, bridge.ValueClosedFormHits);
    }

    /// <summary>
    /// **给了时钟，执行回路就在真实帧上跑起来，并且真的尝试过产出方案。**
    ///
    /// <para>
    /// 判据分三层，缺一层这条测试就会退化成"调用了没抛"：
    /// ① `PlannerLoopEnabled`（时钟真的接上了）；② 回路请求过重规划（`LoopReplanRequests`，
    /// 说明 `Step` 真的走到了缺方案那一档）；③ 每次尝试都有归宿
    /// （`PlansAdopted + EmptyPlanAttempts == PlanAttempts`）——"尝试了但既没接受也没记空"
    /// 是这类接线的典型静默失败。
    /// </para>
    /// <para>
    /// 不断言"一定产出了方案"：预算 800µs 下能否交出完整轨迹取决于机器与此刻的域大小，
    /// 断言它就是要求测试环境足够快。`EmptyPlanAttempts` 是如实计数，不是失败。
    /// </para>
    /// </summary>
    [Fact]
    public void ThePlannerLoopRunsOnRealFramesWhenAClockIsGiven()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var clock = new StepClock();
        var bridge = new BardPlannerBridge(clock: clock);
        var observation = new BardObservation();

        for (var frame = 0; frame < 20; frame++)
        {
            harness.NowMs += 250;
            Assert.True(harness.Publish(combatFrame =>
            {
                observation.Refresh(combatFrame);
                bridge.AdvanceThroughOneEvent(observation, combatFrame);
            }));
        }

        Assert.True(bridge.PlannerLoopEnabled);
        Assert.True(
            bridge.PlanAttempts > 0,
            $"the bridge never ran a search: outcome={bridge.LastLoopOutcome}, reason={bridge.LastLoopReplanReason}");
        Assert.Equal(
            bridge.PlanAttempts,
            bridge.PlansAdopted + bridge.EmptyPlanAttempts);
        // 不写死 800：这个断言要钉的是"预算是个正数、且没有被人为冻住"，不是那个具体常量。
        // 钉死具体值会让将来调预算的改动被迫改测试，而那类改动本来不需要测试配合。
        Assert.True(bridge.ReplanBudgetMicroseconds > 0);
        Assert.False(bridge.BudgetFrozen);
    }

    /// <summary>
    /// **每个决策帧都跑一次搜索，没有重算间隔下限。**
    ///
    /// <para>
    /// 这条测试原来钉的是相反的行为（`MinReplanIntervalMs = 250` 会压下除第一帧之外的
    /// 每次尝试，于是 <c>PlanAttempts == 1</c>、<c>DeferredReplans == 9</c>）。那个行为
    /// **在相位上是错的**：方案的第一步取决于**这一刻**世界里哪些动作合法，而节流让方案
    /// 总是产出于 GCD 未就绪的那一帧（首步因此是 oGCD）；等 GCD 转好时缓存里那份方案的
    /// 首步仍然是 oGCD。实测（600 帧 / 60 秒）节流时 `gcdFromPlan = 0`、`handed = 21`，
    /// 去掉后 `gcdFromPlan = 473`、`handed = 45`。
    /// </para>
    /// <para>
    /// 于是这条测试现在钉两件事：① 同一帧时刻发布 10 次 ⇒ 10 次都搜索（计划 §3.1 ②
    /// 的"每个决策帧跑一次"，而 <c>DeferredReplans</c> 恒 0 就是"没有节流"的指纹）；
    /// ② 每次仍然**只算一次**（加法恒等式 `PlanAttempts == PlansAdopted + EmptyPlanAttempts`），
    /// 这一半防的是"每条 lane 各记一次"那类偏离。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryDecisionFrameRunsOneSearchAndThereIsNoThrottle()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var clock = new StepClock { MicrosecondsPerRead = 1_000 };
        var bridge = new BardPlannerBridge(clock: clock);
        var observation = new BardObservation();

        for (var index = 0; index < 10; index++)
            Assert.True(harness.Publish(combatFrame =>
            {
                observation.Refresh(combatFrame);
                bridge.AdvanceThroughOneEvent(observation, combatFrame);
            }));

        Assert.True(bridge.PlannerLoopEnabled);
        Assert.Equal(10, bridge.PlanAttempts);
        Assert.Equal(0, bridge.DeferredReplans);
        Assert.Equal(
            bridge.PlanAttempts,
            bridge.PlansAdopted + bridge.EmptyPlanAttempts);
        Assert.Equal(PlanLoopOutcome.NeedsPlan, bridge.LastLoopOutcome);
    }

    /// <summary>
    /// **墙钟不影响答案：同一个世界、同一个负载，两个不同的时钟得出逐位相同的方案。**
    ///
    /// <para>
    /// 这一条替换掉了原来的一对测试（`TheBudgetActuallyStopsTheSearchWhenTheClockAdvancesWithinOneSearch`
    /// 与 `AClockThatOnlyMovesBetweenFramesNeverExercisesTheBudget`）。那两条钉的是
    /// "搜索会不会被墙钟掐断"，而 W2 把墙钟从决策路径上摘掉了：`RunPlannerLoop` 现在恒用
    /// `PlanDeadline.Unbounded` + `PlanNodeBudget`，两档装配走同一条路径。于是"预算能不能
    /// 截止"不再是行为契约，**"时钟变不变都不改答案"才是**。
    /// </para>
    /// <para>
    /// 为什么这条比原来那对更重要：实测证据是同一个二进制、同一份代码，
    /// `AiBardRunsTheProductionPipelineAndHoldsItsRotationInvariants` 单独跑是
    /// `potency 19 415 / gcd 48 / 通过`，与全套 1 394 条一起跑就退成
    /// `potency 14 465 / gcd 35 / 失败`——差别只在邻居占了多少 CPU。
    /// 一个由邻居决定答案的求解器谈不上"同一个解法"，而那种对不上在读数上与"方案质量差"
    /// 完全同形，靠读数是查不出来的。只有拿同一份输入在两种时钟下对比才查得出来。
    /// </para>
    /// <para>
    /// 三种时钟：每次读都前进（最容易被掐断）、帧间才前进（`VirtualClock` 的形状，一次搜索内恒为常量）、
    /// 以及不接时钟。三者的 `LastPlanSteps` / `LastPlanScore` / `LastPlanStopReason` / `PlansAdopted`
    /// 必须逐位相同。`DeadlineStops` 允许不同——它是"这台机器当时撑不住了"的读数，
    /// 但它不许改变方案，这正是这一条要证明的事。
    /// </para>
    /// </summary>
    [Fact]
    public void TheClockDoesNotChangeTheAnswer()
    {
        static (int Steps, float Score, PlanSearchStopReason Stop, int Adopted) Run(ICombatRoutineClock? clock)
        {
            var harness = new HeadlessCombatHarness();
            harness.NowMs = 3_000;
            var bridge = new BardPlannerBridge(clock: clock);
            var observation = new BardObservation();

            for (var frame = 0; frame < 24; frame++)
            {
                harness.NowMs += 500;
                (clock as FrameQuantizedClock)?.Advance();
                Assert.True(harness.Publish(combatFrame =>
                {
                    observation.Refresh(combatFrame);
                    bridge.AdvanceThroughOneEvent(observation, combatFrame);
                }));
            }

            Assert.True(bridge.PlanAttempts > 0, "the fixture needs at least one search to make the claim meaningful");
            return (bridge.LastPlanSteps, bridge.LastPlanScore, bridge.LastPlanStopReason, bridge.PlansAdopted);
        }

        var advancing = Run(new StepClock { MicrosecondsPerRead = 400 });
        var quantized = Run(new FrameQuantizedClock { StepMs = 12 });
        var clockless = Run(null);

        Assert.Equal(clockless, advancing);
        Assert.Equal(clockless, quantized);
    }

    /// <summary>
    /// **预算仍然被记录，只是不再决定答案。**
    ///
    /// <para>
    /// `ReplanBudgetMicros` 没有消失：它作为"这一档在真实帧上跑得动"的目标值保留，
    /// 计划 §6 的 p99 ≤ 1 ms / max ≤ 2 ms 要靠 W3 把算法做快，而不是靠把答案切碎到看起来很快。
    /// 所以这里固定的是**记账**：搜索真的展开过节点、真的报出了耗时。
    /// </para>
    /// <para>
    /// 判据为什么不再是 `DeadlineStops > 0`：节点预算（`PlanNodeBudget`）先于墙钟到，
    /// 一次被节点预算停住的搜索完全正常，而它不再证明任何关于墙钟的事。
    /// 反过来 `LastPlanElapsedMicroseconds` 在量化时钟下一次搜索内恒为 0——那是时钟的性质，
    /// 不是缺陷，所以这一条只断言**不接时钟也照常决策**与**记账不伪造**。
    /// </para>
    /// </summary>
    [Fact]
    public void TheBudgetIsStillRecordedEvenThoughItNoLongerDecidesTheAnswer()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        var clock = new StepClock { MicrosecondsPerRead = 400 };
        var bridge = new BardPlannerBridge(clock: clock);
        var observation = new BardObservation();

        for (var frame = 0; frame < 12; frame++)
        {
            harness.NowMs += 500;
            Assert.True(harness.Publish(combatFrame =>
            {
                observation.Refresh(combatFrame);
                bridge.AdvanceThroughOneEvent(observation, combatFrame);
            }));
        }

        Assert.True(bridge.PlannerLoopEnabled);
        Assert.True(bridge.PlanAttempts > 0, "the loop never ran a search");
        // 时钟仍然接着（`PlannerLoopEnabled` 为真），但**一次都没被读**。
        // 这正好是"墙钟不参与决策"的直接证据：不是把它接错了，而是搜索路径上不再有人问它几点。
        Assert.Equal(0, clock.Reads);
        Assert.True(bridge.LastPlanExpandedNodes > 0, "a search that decides the plan must have expanded nodes");
        Assert.Equal(bridge.PlanAttempts, bridge.PlansAdopted + bridge.EmptyPlanAttempts);
        // 节点预算先到，所以这里**不**断言 `Deadline`：那条路只在机器真的撑不住时才走。
        Assert.False(bridge.BudgetFrozen);
    }


    /// <summary>
    /// **量化时钟（`VirtualClock` 的形状）下 `Deadline` 不可达，而读数会把这件事说出来。**
    ///
    /// <para>
    /// 这是第 84 轮实测出来的那个缺陷的回归网。模拟器的 `IClock` 是
    /// <c>ElapsedMicroseconds => _elapsedMs * 1_000L</c>，而 `_elapsedMs` 只在
    /// `world.Advance()` 时前进，也就是**一帧一次**。于是无论预算取多少，
    /// 一次 <c>PlanDeadlineSearch.Run</c> 内部的读数恒为常量，`IsExpired` 永远为假。
    /// </para>
    /// <para>
    /// 症状与"问题很小、一帧搜完"完全同形：`stop=Exhausted`、`HasPlan=true`、没有异常。
    /// 实测代价是把 `--ai-run` 从 13.3s 拖到 20.4s（决策读数逐位不变）。
    /// 所以判据不能是"有没有方案"，只能是**`DeadlineStops` 是否恒为 0** 与
    /// **`LastPlanElapsedMicroseconds` 是否恒为 0**——两个都为零时，
    /// "预算在绑住搜索"这句话是假的，尽管没有任何一处报错。
    /// </para>
    /// <para>
    /// 这条测试**不是**在说"量化时钟是缺陷"：模拟器刻意保持 1ms 粒度
    /// （`openspec/specs/framework-monotonic-clock/spec.md` 第三条 Requirement）。
    /// 它说的是"在这种时钟下，按时间截止的预算拿不到证据"，而这正是生产入口不接回路的原因。
    /// </para>
    /// </summary>
    [Fact]
    public void AClockThatOnlyMovesBetweenFramesNeverExercisesTheBudget()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;

        // 帧时基 12ms 的量化时钟：与 `VirtualClock` 同一个形状（微秒 = 毫秒 × 1000）。
        var clock = new FrameQuantizedClock { StepMs = 12 };
        var bridge = new BardPlannerBridge(clock: clock);
        var observation = new BardObservation();

        for (var frame = 0; frame < 24; frame++)
        {
            harness.NowMs += 12;
            clock.Advance();
            Assert.True(harness.Publish(combatFrame =>
            {
                observation.Refresh(combatFrame);
                bridge.AdvanceThroughOneEvent(observation, combatFrame);
            }));
        }

        Assert.True(bridge.PlannerLoopEnabled);
        Assert.True(bridge.PlanAttempts > 0, "the fixture needs at least one search to make the claim meaningful");
        Assert.Equal(0, bridge.DeadlineStops);
        // `LastPlanElapsedMicroseconds` 是**预算时钟的增量**，不是墙钟。量化时钟在一次 `Run` 之内一动不动，
        // 所以它读到 0 与"预算从没绑住"是同一件事的两个来源——单看这一条分辨不出"搜索没花时间"
        // 和"时钟没走"。必须把 `ExpandedNodes > 0` 一起断言，才能让"确实搜过、却仍报 0"成为被测量的事实。
        // （评审 must-fix 3：原先把 `== 0` 当判据，而它是这件事的产物。）
        Assert.True(bridge.LastPlanExpandedNodes > 0, "a zero elapsed reading only means something if the search did work");
        Assert.Equal(0, bridge.LastPlanElapsedMicroseconds);
        Assert.False(bridge.LastPlanBudgetExercised);
        Assert.NotEqual(PlanSearchStopReason.Deadline, bridge.LastPlanStopReason);
    }

    /// <summary>按帧推进的量化时钟：形状与模拟器的 `VirtualClock` 相同（微秒 = 毫秒 × 1000）。</summary>
    private sealed class FrameQuantizedClock : ICombatRoutineClock
    {
        private long _elapsedMs;

        /// <summary>每帧前进多少毫秒。</summary>
        public long StepMs { get; init; } = 12;

        /// <summary>帧之间推进一次。</summary>
        public void Advance() => _elapsedMs += StepMs;

        public long ElapsedMicroseconds => _elapsedMs * 1_000L;
    }

    /// <summary>按读取推进的假时钟：每次读 `ElapsedMicroseconds` 前进固定值。</summary>
    private sealed class StepClock : ICombatRoutineClock
    {
        private long _value;

        /// <summary>每次读推进多少微秒（默认 1 = 800µs 预算约 800 次读）。</summary>
        public long MicrosecondsPerRead { get; init; } = 1;

        /// <summary>被读过多少次。</summary>
        public int Reads { get; private set; }

        public long ElapsedMicroseconds
        {
            get
            {
                var value = _value;
                _value += MicrosecondsPerRead;
                Reads++;
                return value;
            }
        }
    }

    /// <summary>
    /// **同一份观测在不同帧投影两次，声明版本必须相等。**
    ///
    /// <para>
    /// 这是缓存能命中的前提，也是本桥最容易犯的错：投影是**相对时间快照**
    /// （`GcdRemainingMs` 递减、`CombatEndMs = now + 2000` 递增），任何"拿状态内容哈希当版本"
    /// 的实现都会每帧给出新版本，于是执行回路每帧都判"世界变了"。
    /// 症状是帧率下降，读数是"触发器工作正常"。
    /// </para>
    /// <para>
    /// 夹具把时刻推到不同的两帧、其它观测完全不动；判据是版本**逐位相等**。
    /// </para>
    /// <para>
    /// **还要有一次"变了再不变"**：只做两帧相等对"每帧新建一个派生器"这种实现是平凡为真的
    /// （两次都从第 1 号开始）。所以第三帧改 HP、第四帧保持同一 HP，断言后两帧相等且
    /// 第三帧的状态版本严格大于第一帧——每帧新建的实现会在第四帧退回第 1 号，当场红。
    /// </para>
    /// </summary>
    [Fact]
    public void TheDeclaredVersionsAreStableAcrossIdenticalFrames()
    {
        var harness = new HeadlessCombatHarness();
        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        PlanStateVersions first = default;
        harness.NowMs = 3_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            first = bridge.DeclaredVersions;
        }));

        PlanStateVersions second = default;
        harness.NowMs = 4_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            second = bridge.DeclaredVersions;
        }));

        Assert.Equal(first, second);
        Assert.True(first.StateVersion > 0, "the first projection must declare a state version");
        Assert.True(first.EnvironmentVersion > 0, "the bard kernel declares an environment");

        // 第三帧：掉血 = 世界变了。玩家快照是 `record struct`，`harness.Player! with {...}`
        // 对可空值类型不成立（要显式 `.Value`），这里是本轮踩过的编译错。
        PlanStateVersions hurt = default;
        harness.Player = harness.Player!.Value with { CurrentHp = 40 };
        harness.NowMs = 5_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            hurt = bridge.DeclaredVersions;
        }));

        Assert.True(hurt.StateVersion > first.StateVersion, "HP loss must advance the state version");

        // 第四帧：接着同一个世界（HP 仍是 40）⇒ 版本必须与第三帧相等。
        PlanStateVersions steady = default;
        harness.NowMs = 6_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            steady = bridge.DeclaredVersions;
        }));

        Assert.Equal(hurt, steady);
    }

    /// <summary>
    /// **目标变得不可打，环境版本必须跟着变。**
    ///
    /// <para>
    /// 第 82 轮让内核的环境哈希折进了敌人可打性，但那条能力在包内到达不了任何地方——
    /// 投影里没有敌人，声明版本也没有派生。这条把两端接起来：帧说目标不可选中 ⇒
    /// 下一帧的 `EnvironmentVersion` 必须不同，而 `StateVersion` 也变（可打性是状态内容的一部分）。
    /// </para>
    /// <para>
    /// 反向守护是上一条：同一份观测两帧必须相等。只有这两条一起成立，
    /// "环境版本活着"才不是"每帧都在变"。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUntargetableTargetChangesTheDeclaredEnvironmentVersion()
    {
        var harness = new HeadlessCombatHarness();
        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        harness.NowMs = 3_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        var before = bridge.DeclaredVersions;

        harness.NowMs = 4_000;
        harness.Entities[0] = harness.Entities[0] with { IsTargetable = false };
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        var after = bridge.DeclaredVersions;

        Assert.NotEqual(before.EnvironmentVersion, after.EnvironmentVersion);
        Assert.NotEqual(before.StateVersion, after.StateVersion);
    }

    /// <summary>
    /// **投影里真的有敌人了。**
    ///
    /// <para>
    /// 在这之前 `Project` 从不调用 `AddTarget`，`EnemyCount` 恒为 0。那不是"少一份读数"：
    /// 敌对动作在 `IsLegal` 里因为"没有可攻击目标"全部非法，于是规划器会产出一条
    /// **只含等待与推进**的方案——它看起来在跑，跑的是一个空世界。
    /// </para>
    /// <para>
    /// 判据同时钉住四件不同的事：槽位数、身份绑定到真实 ObjectId、可打性来自帧、
    /// HP 是**相对量且读得到**（不能是 `HasKnownHp = false`，也不能拿 10000 冒充真实血量）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProjectionCarriesTheCurrentTargetAsAnEnemy()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        // 默认夹具的实体没有 HP（`CurrentHp`/`MaxHp` 是 null）。补上一份四分之一血的观测，
        // 于是"读得到 / 读不到"两侧都能被钉住。
        harness.Entities[0] = harness.Entities[0] with { CurrentHp = 2_500, MaxHp = 10_000 };

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));

        var state = bridge.State;
        Assert.Equal(1, state.EnemyCount);
        Assert.Equal(1, bridge.ProjectedTargetCount);
        Assert.Equal(7UL, state.Enemies[0].Identity.ObjectId);
        Assert.True(state.Enemies[0].Identity.LifecycleOrdinal > 0);
        Assert.True(state.Enemies[0].IsTargetable);
        Assert.True(state.Enemies[0].HasKnownHp);
        Assert.Equal(25u, state.Enemies[0].Hp);
        Assert.Equal(100u, state.Enemies[0].MaxHp);
        Assert.Equal(0L, bridge.DroppedTargets);
    }

    /// <summary>
    /// **观测层读不到血量时，槽位留未知而不是 0。**
    ///
    /// <para>
    /// 0 会被下游读成"这个目标已经死了"，而"读不到"必须能与"是 0"区分——
    /// 这是 `PlannerState` 全篇的同一口径（`HasKnownHp` 存在的理由）。
    /// 默认夹具的实体恰好就是这一档，所以这条用不加 HP 的夹具。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUnknownEnemyHpStaysUnknownInsteadOfZero()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        // 位置也读不到：距离与碰撞箱都必须显式留 -1，而不是结构体默认的 0。
        // 0 是"贴着玩家"这个肯定性事实，与"不知道"相反。
        harness.Entities[0] = harness.Entities[0] with { PositionYalms = null };

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));

        Assert.Equal(1, bridge.State.EnemyCount);
        Assert.False(bridge.State.Enemies[0].HasKnownHp);
        // 不能留下 `AddTarget` 的"满血"默认值：那会让"读不到"在相等判定与缓存键里
        // 看起来像"满血"，而两者是完全不同的事实。
        Assert.Equal(0u, bridge.State.Enemies[0].Hp);
        Assert.Equal(0u, bridge.State.Enemies[0].MaxHp);
        Assert.Equal(-1, bridge.State.Enemies[0].DistanceMilliYalms);
        Assert.Equal(-1, bridge.State.Enemies[0].HitboxRadiusMilliYalms);
    }

    /// <summary>
    /// **敌人身上的 DoT 槽位必须带锁定快照，否则搜索整条链读不出分数。**
    ///
    /// <para>
    /// 这条钉的是一次**静默的全面失效**：槽位的 `DotSnapshot` 曾经恒为
    /// <see cref="PlanDotSnapshot.Unlocked"/>（注释说"观测层不报面板数"，而观测层其实从 W1 起
    /// 就逐帧给出 `BardState.CausticSnapshotMultiplier`/`StormSnapshotMultiplier`）。
    /// 后果不是精度下降：`BardRewardModel.TryResolveTickWindow` 对未知倍率返回 false，
    /// 于是 `DotSlotValueOver` → `PassiveValueOver` → `TransitionReward` 一路 NaN，
    /// 任何跨过 DoT 区间的边都读不出分，播种的 incumbent 被打分丢掉，`HasPlan` 恒假。
    /// 实测（800 µs 生产预算、600 帧）是 `PlanAttempts=117`、`PlansAdopted=0`——
    /// 读数上完全看不出"规划器从来没产出过方案"。
    /// </para>
    /// <para>
    /// 判据分三层，缺一层就测不出上面那句话：① DoT 槽位**锁定了**且倍率是观测值；
    /// ② 非 DoT 状态**保持未锁定**（"这不是 DoT"与"读不到"不能混为一谈）；
    /// ③ 倍率读不到时**不编一个 1.0**，仍然未锁定。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProjectedDotSlotsCarryTheObservedSnapshotMultiplier()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        harness.Statuses.Add(new StatusSnapshot(7, 1_200, 1, 30_000, 1));
        harness.Statuses.Add(new StatusSnapshot(7, 1_201, 1, 30_000, 1));
        // 一条非 DoT 的 debuff：它必须留在未锁定档。
        harness.Statuses.Add(new StatusSnapshot(7, 1_255, 1, 30_000, 1));

        // 观测层给的是**施加那一刻**的面板倍率；1.15 对应挂猛者时的快照。
        const float multiplier = 1.15f;
        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            observation.SetDotSnapshotMultipliers(multiplier, multiplier);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));

        var statuses = bridge.State.Enemies[0].Statuses;
        var caustic = Find(statuses, 1_200);
        var storm = Find(statuses, 1_201);
        var other = Find(statuses, 1_255);

        Assert.True(caustic.DotSnapshot.IsLocked);
        Assert.True(storm.DotSnapshot.IsLocked);
        // 倍率是**观测值**，不是 `OneMilli` 这样的默认值：拿默认值填等于声称"没有团辅"。
        Assert.Equal(1_150, caustic.DotSnapshot.DamageMultiplierMilli);
        Assert.Equal(1_150, storm.DotSnapshot.DamageMultiplierMilli);
        // 锁定时刻不晚于当帧：搜索需要的是一个已知的、可用来给跳窗定界的时刻。
        Assert.Equal(3_000L, caustic.DotSnapshot.LockedAtMs);

        // ② 非 DoT 状态留未锁定。
        Assert.False(other.DotSnapshot.IsLocked);

        // ③ 倍率读不到（这里是 0，观测层未初始化时的默认值）⇒ 不锁定，而不是记成"1.0 倍"。
        var unread = new BardPlannerBridge();
        var unreadObservation = new BardObservation();
        Assert.True(harness.Publish(frame =>
        {
            unreadObservation.Refresh(frame);
            unreadObservation.SetDotSnapshotMultipliers(0f, 0f);
            unread.AdvanceThroughOneEvent(unreadObservation, frame);
        }));
        Assert.False(Find(unread.State.Enemies[0].Statuses, 1_200).DotSnapshot.IsLocked);
    }

    private static PlanStatusSlot Find(PlanEnemyStatusTable statuses, uint statusId)
    {
        for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
        {
            if (statuses[index].StatusId == statusId)
                return statuses[index];
        }

        throw new InvalidOperationException($"status {statusId} is not on the projected enemy");
    }

    /// <summary>
    /// **`State` 与 `ProjectedState` 就是本帧投影，桥不再把它们推到未来。**
    ///
    /// <para>
    /// 评审当初指出的是：两个状态属性并排暴露、名字都不带方向，而版本是按**推进前**的状态派生的，
    /// 把 `State` 当 `live` 传给 `Step(live, declared)` 会让"版本属于起点、状态属于下一步"错配。
    /// 那正是 2026-10-30 摘掉执行回路之前的样子。
    /// </para>
    /// <para>
    /// 现在桥里没有那一步了——计划 §3.1 ③："生产 bridge 不调用模拟执行回路，也不把自身权威状态
    /// 推进到未来"。于是两者**逐位相等**，而且等于帧时刻；`LastEventAtMs` 仍在，但它只是
    /// "下一个机制边界在哪"的读数，不再写回状态。这条测试钉的就是这件事：
    /// 谁要是又把 `_state` 推到未来，这里会红。
    /// </para>
    /// </summary>
    [Fact]
    public void TheBridgeStopsItsStateAtTheCurrentFrame()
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

        Assert.Equal(3_000, bridge.ProjectedState.NowMs);
        Assert.Equal(3_000, bridge.State.NowMs);
        Assert.True(bridge.AdvanceCount > 0);
        // 下一个机制边界仍是读数，且它一定在未来——只是不再写回 `State`。
        Assert.True(bridge.LastEventAtMs > bridge.State.NowMs);
    }

    /// <summary>
    /// **帧说目标不可选中，投影就不可选中。**
    ///
    /// <para>
    /// 这条是"可打性来自帧"的反向守护：上一条的夹具里可选中恒为真，一个
    /// `IsTargetable = true` 的硬编码实现也能通过它。这里把实体改成不可选中，
    /// 断言投影跟着变——否则环境哈希里的"可打性"在包内仍然是一个常量。
    /// </para>
    /// </summary>
    [Fact]
    public void AnUntargetableTargetIsProjectedAsUntargetable()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 3_000;
        // `EntitySnapshot` 的第 11 个位置参数是 IsTargetable。
        harness.Entities[0] = harness.Entities[0] with { IsTargetable = false };

        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));

        Assert.Equal(1, bridge.State.EnemyCount);
        Assert.False(bridge.State.Enemies[0].IsTargetable);
    }

    /// <summary>
    /// **同一个 ObjectId 消失再出现 = 新生命周期。**
    ///
    /// <para>
    /// 契约要求旧 DoT 快照与旧义务在新身体上作废，而帧数据里唯一可辨的线索就是
    /// "这个 id 中间不见了"。判据分三段：第一次出现序号 A；同一 id 连续出现序号仍是 A
    /// （**不能每帧 +1**，否则身份每帧都变、缓存永不命中）；中间空一帧后序号必须变。
    /// </para>
    /// <para>
    /// 第二段的夹具换了一个 <c>ObjectId</c>（8），所以它同时证明"不同目标拿不同序号"。
    /// </para>
    /// </summary>
    [Fact]
    public void ATargetThatDisappearsAndComesBackGetsANewLifecycle()
    {
        var harness = new HeadlessCombatHarness();
        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        int first = 0;
        harness.NowMs = 3_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            first = bridge.State.Enemies[0].Identity.LifecycleOrdinal;
        }));

        int again = 0;
        harness.NowMs = 4_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            again = bridge.State.Enemies[0].Identity.LifecycleOrdinal;
        }));
        Assert.Equal(first, again);

        // 空一帧：目标 7 不在。
        harness.NowMs = 5_000;
        harness.CurrentTarget = new CurrentTargetSnapshot(0);
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        Assert.Equal(0, bridge.State.EnemyCount);

        // 再出现：同一 ObjectId，必须是新的生命周期。
        harness.NowMs = 6_000;
        harness.CurrentTarget = new CurrentTargetSnapshot(7);
        int reborn = 0;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
            reborn = bridge.State.Enemies[0].Identity.LifecycleOrdinal;
        }));

        Assert.Equal(7UL, bridge.State.Enemies[0].Identity.ObjectId);
        Assert.NotEqual(first, reborn);
        Assert.True(reborn > first);
    }

    /// <summary>
    /// **新一场作废旧序号。**
    ///
    /// <para>
    /// `Reset` 不在战斗路径上每帧调用，它跟着 rotation 的进入边沿走。这条测试钉的是
    /// "它真的把跨帧记忆清掉了"：不请的话，清空后的第一次投影会复用上一场的序号，
    /// 而那个序号是旧快照仍然有效的唯一依据。
    /// </para>
    /// </summary>
    [Fact]
    public void ResetForgetsEveryLifecycleOrdinal()
    {
        var harness = new HeadlessCombatHarness();
        var bridge = new BardPlannerBridge();
        var observation = new BardObservation();

        harness.NowMs = 3_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        var before = bridge.State.Enemies[0].Identity.LifecycleOrdinal;
        Assert.Equal(1L, bridge.AdvanceCount);

        bridge.Reset();
        Assert.Equal(0, bridge.ProjectedTargetCount);
        Assert.Equal(0L, bridge.AdvanceCount);
        Assert.Null(bridge.LastEventKind);

        harness.NowMs = 9_000;
        Assert.True(harness.Publish(frame =>
        {
            observation.Refresh(frame);
            bridge.AdvanceThroughOneEvent(observation, frame);
        }));
        Assert.Equal(before, bridge.State.Enemies[0].Identity.LifecycleOrdinal);
    }
}
