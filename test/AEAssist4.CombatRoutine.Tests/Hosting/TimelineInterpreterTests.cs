using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 时间轴树解释器的行为回归网：顺序推进、等待与边沿、并行两种完成策略、循环与防自旋、
// 帧时钟延迟、暂停不重放、变量读写、发布拒绝与 run 生命周期。
public sealed class TimelineInterpreterTests
{
    // 逐帧复用一个夹具：run 状态要跨帧才看得出来，每帧新建会把状态丢掉。
    private readonly HeadlessCombatHarness _harness = new();

    [Fact]
    public void SequenceRunsConsecutiveActionsInTheSameFrame()
    {
        var timeline = Loaded(
            new TimelineSequenceNode(
            [
                Action(new NamedCommandInvocationAction("first")),
                Action(new NamedCommandInvocationAction("second"))
            ]));

        Assert.Equal(["first", "second"], Names(Frame(timeline)));
        Assert.Empty(Frame(timeline));
    }

    [Fact]
    public void WaitBlocksTheRestOfTheSequenceUntilTheConditionHolds()
    {
        var timeline = Loaded(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(Territory(2)),
                Action(new NamedCommandInvocationAction("after"))
            ]));

        Assert.Empty(Frame(timeline));
        Assert.Empty(Frame(timeline));
        Assert.Equal(["after"], Names(Frame(timeline, territoryId: 2)));
    }

    [Fact]
    public void WaitIsLevelTriggeredSoALoopFiresOncePerFrameWhileTrue()
    {
        // 无限循环 + 恒真等待 = 旧表模型的 WhileTrue：条件成立期间每帧恰好派发一次。
        var timeline = Loaded(
            new TimelineLoopNode(0,
            [
                new TimelineWaitNode(new TimelineConstantCondition(TimelineTruth.True)),
                Action(new NamedCommandInvocationAction("tick"))
            ]));

        Assert.Equal(["tick"], Names(Frame(timeline)));
        Assert.Equal(["tick"], Names(Frame(timeline)));
    }

    [Fact]
    public void RiseEdgeNeedsTheConditionToHaveBeenFalseFirst()
    {
        // "先见假、再见真"：上升沿要的是一次真变化，起手就为真时不该触发。
        var timeline = Loaded(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(new TimelineNotCondition(Territory(2))),
                new TimelineWaitNode(Territory(2)),
                Action(new NamedCommandInvocationAction("rose"))
            ]));

        // 起手条件就为真：必须先见到它为假。
        Assert.Empty(Frame(timeline, territoryId: 2));
        Assert.Empty(Frame(timeline));
        Assert.Equal(["rose"], Names(Frame(timeline, territoryId: 2)));
    }

    [Fact]
    public void ParallelWaitAllCompletesOnlyAfterEveryBranch()
    {
        var timeline = Loaded(
            new TimelineSequenceNode(
            [
                new TimelineParallelNode(TimelineParallelMode.WaitAll,
                [
                    new TimelineSequenceNode(
                    [
                        new TimelineWaitNode(Territory(2)),
                        Action(new NamedCommandInvocationAction("left"))
                    ]),
                    Action(new NamedCommandInvocationAction("right"))
                ]),
                Action(new NamedCommandInvocationAction("after"))
            ]));

        // 右分支同帧完成、左分支还在等 → 整体没完成，"after" 不该出现。
        Assert.Equal(["right"], Names(Frame(timeline)));
        Assert.Equal(["left", "after"], Names(Frame(timeline, territoryId: 2)));
    }

    [Fact]
    public void ParallelFirstWinsDropsTheLosingBranch()
    {
        var timeline = Loaded(
            new TimelineParallelNode(TimelineParallelMode.FirstWins,
            [
                new TimelineSequenceNode(
                [
                    new TimelineWaitNode(Territory(2)),
                    Action(new NamedCommandInvocationAction("slow"))
                ]),
                new TimelineSequenceNode(
                [
                    new TimelineDelayNode(0),
                    Action(new NamedCommandInvocationAction("fast"))
                ])
            ]));

        Assert.Equal(["fast"], Names(Frame(timeline)));
        // 赢家已定，慢分支作废：它的条件之后再成立也不派发。
        Assert.Empty(Frame(timeline, territoryId: 2));
    }

    [Fact]
    public void DelayWaitsOnTheFrameClock()
    {
        var timeline = Loaded(
            new TimelineSequenceNode(
            [
                new TimelineDelayNode(1_000),
                Action(new NamedCommandInvocationAction("delayed"))
            ]));

        Assert.Empty(Frame(timeline, nowMs: 100));
        Assert.Empty(Frame(timeline, nowMs: 1_099));
        Assert.Equal(["delayed"], Names(Frame(timeline, nowMs: 1_100)));
    }

    [Fact]
    public void AFiniteLoopBurnsNoFrameWhenItsDelayHasAlreadyElapsed()
    {
        // 一个 delay(0) 的三轮循环在同一帧里跑完：delay 的判定是"进入该节点之后经过指定毫秒"，
        // 0 毫秒在第一轮就已经满足，第 2、3 轮没有理由再各等一帧。
        var timeline = Loaded(
            new TimelineLoopNode(3,
            [
                new TimelineDelayNode(0),
                Action(new NamedCommandInvocationAction("round"))
            ]));

        // 同一帧内派发三次，而且是同一次 Tick 里跑完的。若第 2 轮起被上一轮记下的"本帧已触发"
        // 挡下，三轮就要跨三帧。
        Assert.Equal(["round", "round", "round"], Names(Frame(timeline)));

        // 三轮已经走完：下一帧什么都不再派发。这条是"一帧跑完"的另一半——只看第一帧的
        // 三个动作，分不出"三轮都在这一帧"与"这一帧一轮、后面还有两轮没跑"。
        Assert.Empty(Frame(timeline));
    }

    [Fact]
    public void EveryRoundOfAFiniteLoopWaitsItsOwnDelay()
    {
        // delay 的每一轮都按自己的毫秒数阻塞，而不是"第 2 轮起 deadline 根本不参与判断"。
        // 若截止时刻只记在第一轮、且第 2 轮起被 `_firedFrame` 挡下，那份 deadline 就再没被读过，
        // 与文档写的"阻塞到进入该节点之后经过指定毫秒"对不上。
        //
        // 注意"进入第 2 轮"这个时刻：第 1 轮的 delay 到点时那一帧翻轮就发生在同一帧，
        // 所以第 2 轮的 50ms 是从 150 起算、到 200 到点，而不是从 200 起算。断言按这个口径写。
        var timeline = Loaded(
            new TimelineLoopNode(3,
            [
                new TimelineDelayNode(50),
                Action(new NamedCommandInvocationAction("round"))
            ]));

        Assert.Empty(Frame(timeline, nowMs: 100));                     // 第 1 轮：进入 delay，截止 150
        Assert.Equal(["round"], Names(Frame(timeline, nowMs: 150)));    // 第 1 轮到点，同帧翻进第 2 轮
        Assert.Empty(Frame(timeline, nowMs: 199));                     // 第 2 轮：截止 200，还差 1ms
        Assert.Equal(["round"], Names(Frame(timeline, nowMs: 200)));    // 第 2 轮到点，同帧翻进第 3 轮
        Assert.Empty(Frame(timeline, nowMs: 249));                     // 第 3 轮：截止 250
        Assert.Equal(["round"], Names(Frame(timeline, nowMs: 250)));    // 第 3 轮到点
        Assert.Empty(Frame(timeline, nowMs: 400));                     // 三轮走完
    }

    [Fact]
    public void AnInfiniteDelayLoopNeverReentersItsDelayWithinOneFrame()
    {
        // 重入守卫的钉子：`delay(0)` 的每一轮都不阻塞，所以"翻轮放行本帧已触发标记"这件事
        // 只对有限循环做。放给无限循环，`loop(0)[delay 0]` 会在一次 Tick 里一路重入下去。
        //
        // 判据是"每帧恰好一次"：每条断言都在同一帧内就该成立，所以守卫一旦被误删，
        // 这里会当场报"派发了 N 个 tick"而不是挂死（步数上限 512 兜住了自旋——
        // 这正是 `TimelineLimits.MaxStepsPerFrame` 那条兜底存在的意义）。
        var timeline = Loaded(
            new TimelineLoopNode(0,
            [
                new TimelineDelayNode(0),
                Action(new NamedCommandInvocationAction("tick"))
            ]));

        var frames = 10;
        for (var frame = 0; frame < frames; frame++)
            Assert.Equal(["tick"], Names(Frame(timeline)));   // 每一帧恰好一轮
    }

    [Fact]
    public void ALoopWithoutWaitsDefersDispatchInsteadOfOverflowingTheBuffer()
    {
        // 没有让步点的有限循环会在一帧里跑完所有轮次，每轮都入队一次动作——"动作总数 ≤
        // ActionCapacity"这条发布期校验管不住队列长度，所以队列必须自己兜底：
        // 本帧装不下就整批留到下一帧，既不越界（否则会 IndexOutOfRange），也不悄悄丢掉。
        var timeline = Loaded(new TimelineLoopNode(300, [Action(new NamedCommandInvocationAction("tick"))]));

        var dispatched = 0;
        for (var frame = 0; frame < 5 && dispatched < 300; frame++)
            dispatched += Frame(timeline).Count;
        Assert.Equal(300, dispatched);
    }

    [Fact]
    public void PauseSuppressesDispatchAndDoesNotReplayAfterResume()
    {
        var timeline = Loaded(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(new TimelineEventCondition((byte)CombatEventKind.ActionEffect, 42)),
                Action(new NamedCommandInvocationAction("reacted"))
            ]));

        timeline.SetPaused(true);
        Assert.Empty(Frame(timeline, events: [new(CombatEventKind.ActionEffect, 7, 42, 10, 1, 1)]));

        timeline.SetPaused(false);
        // 暂停期间错过的那条事件不该在恢复后补做。
        Assert.Empty(Frame(timeline));
        Assert.Equal(["reacted"], Names(Frame(timeline, events: [new(CombatEventKind.ActionEffect, 7, 42, 20, 1, 2)])));
    }

    [Fact]
    public void VariablesAreWrittenByActionsAndReadByConditions()
    {
        var timeline = Loaded(
            new TimelineSequenceNode(
            [
                Action(new TimelineVariableMutationAction("ready", TimelineValue.FromBool(true))),
                new TimelineWaitNode(new TimelineVariableCondition("ready", TimelineCompareOperator.Equal, TimelineValue.FromBool(true))),
                Action(new NamedCommandInvocationAction("used"))
            ]),
            new TimelineVariableDefinition("ready", TimelineValueKind.Bool, TimelineValue.FromBool(false)));

        // 变量写入下一帧才落地：第一帧只走到"写变量"那一步，变量表还是默认值。
        Assert.Empty(Frame(timeline));
        Assert.False(timeline.Variables["ready"].Bool);
        Assert.Equal(["used"], Names(Frame(timeline)));
        Assert.True(timeline.Variables["ready"].Bool);
    }

    [Fact]
    public void UndeclaredVariableReadsAsUnknownAndNeverSatisfiesWait()
    {
        var timeline = Loaded(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(new TimelineVariableCondition("missing", TimelineCompareOperator.Equal, TimelineValue.FromBool(false))),
                Action(new NamedCommandInvocationAction("never"))
            ]));

        Assert.Empty(Frame(timeline));
        Assert.Empty(Frame(timeline));
    }

    [Fact]
    public void ConditionsReadRotationFactsAndUnwrittenFactsAreUnknown()
    {
        var facts = new StubFacts();
        var timeline = Loaded(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(new TimelineFactCondition("burst.ready", TimelineCompareOperator.Equal, TimelineValue.FromBool(true))),
                Action(new NamedCommandInvocationAction("armed"))
            ]));

        // 作者还没写过这条事实 -> Unknown，不是 False，所以等待不通过。
        Assert.Empty(Frame(timeline, facts: facts));
        facts.Values["burst.ready"] = TimelineValue.FromBool(true);
        Assert.Equal(["armed"], Names(Frame(timeline, facts: facts)));
    }

    // ───────────── 命名事实的寿命是一次 run，不是一次包加载 ─────────────
    //
    // 生产里 `RotationFactStore` 每个包加载只建一次（RotationManager.cs:320），跨过每一场战斗、
    // 每一次 wipe；而 spec 的 run 生命周期由战斗上下文界定（脱战 / 换运行时会话 / 重新发布复位，
    // openspec/specs/combat-routine-trigger-timeline/spec.md:123-124）。只报真值的 ACR 会把上一场的
    // true 留到下一场，于是 `fact == true` 这种条件在新战斗第一帧就成立——spec 要的是 Unknown
    // （同文件 :67-69 那条 scenario："ACR 还没写过那条事实"）。下面四条各钉一个方向。

    [Fact]
    public void FactsDoNotSurviveIntoTheNextRun()
    {
        var (timeline, facts) = LoadedWithFacts(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(FactEquals("burst.ready", true)),
                Action(new NamedCommandInvocationAction("armed"))
            ]),
            new RotationFactDeclaration("burst.ready", RotationFactKind.Bool));

        // 第一场：ACR 在 OnUpdate 里报 true，而 OnUpdate 跑在时间轴之后，所以时间轴下一帧才读到它。
        Assert.Empty(Frame(timeline, facts: facts));
        facts.SetFact("burst.ready", SettingValue.FromBool(true));
        Assert.Equal(["armed"], Names(Frame(timeline, facts: facts)));

        // 脱战 = 这一场结束（wipe 走的也是这条：死了就离开战斗上下文）。
        Assert.Empty(Frame(timeline, inCombat: false));

        // 第二场第一帧：这一场 ACR 还没报过 → Unknown，不是上一场留下的那份 true。
        Assert.Empty(Frame(timeline, facts: facts));
    }

    [Fact]
    public void AWipeEndsTheRunEvenWhileTheTimelineIsPausedSoFactsDoNotSurvive()
    {
        // wipe 的生产形态：玩家死了 → `executionEnabled=false` → `CombatRoutineService` 把时间轴设成暂停
        // （CombatRoutineService.cs:340），但帧照样逐帧 Tick。复位的判据排在暂停判据之前
        // （TimelineInterpreter.Tick），所以这一场确实结束了——事实必须跟着一起作废。
        var (timeline, facts) = LoadedWithFacts(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(FactEquals("burst.ready", true)),
                Action(new NamedCommandInvocationAction("armed"))
            ]),
            new RotationFactDeclaration("burst.ready", RotationFactKind.Bool));

        facts.SetFact("burst.ready", SettingValue.FromBool(true));
        Assert.Equal(["armed"], Names(Frame(timeline, facts: facts)));

        timeline.SetPaused(true);
        Assert.Empty(Frame(timeline, inCombat: false));
        timeline.SetPaused(false);

        Assert.Empty(Frame(timeline, facts: facts));
    }

    [Fact]
    public void FactsDoNotSurviveARuntimeSessionChange()
    {
        // 换运行时会话（换号 / 宿主重启）同样结束这一场：`RuntimeSessionId` 是登录会话身份，
        // 换它必须让上一场的 run 状态（含事实）一起作废。
        var (timeline, facts) = LoadedWithFacts(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(FactEquals("burst.ready", true)),
                Action(new NamedCommandInvocationAction("armed"))
            ]),
            new RotationFactDeclaration("burst.ready", RotationFactKind.Bool));

        facts.SetFact("burst.ready", SettingValue.FromBool(true));
        Assert.Equal(["armed"], Names(Frame(timeline, facts: facts)));

        _harness.RuntimeSessionId++;
        Assert.Empty(Frame(timeline, facts: facts));
    }

    [Fact]
    public void AFactSetToFalseIsKnownFalseInItsRunAndUnknownInTheNext()
    {
        var (timeline, facts) = LoadedWithFacts(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(FactEquals("gate.open", false)),
                Action(new NamedCommandInvocationAction("known-false"))
            ]),
            new RotationFactDeclaration("gate.open", RotationFactKind.Bool));

        // 第一帧：这一场刚开始，ACR 还没报过 → Unknown。注意两个方向都不成立——
        // "等于 false"也拿不到确凿的真，这正是"没有值"与"已知假"必须分得开的地方。
        Assert.Empty(Frame(timeline, facts: facts));

        // 报过一次显式 false 之后它是已知假：`Equal false` 当场成立，而拿 true 去比必须给出
        // 确凿的 `False`。两条一起才说明这个 false 是"值"，不是"缺失"。
        facts.SetFact("gate.open", SettingValue.FromBool(false));
        Assert.True(facts.TryGetFact("gate.open", out var stored));
        Assert.False(stored.Bool);
        Assert.Equal(TimelineTruth.False, EvaluateOnAFrame(FactEquals("gate.open", true), facts: facts));
        Assert.Equal(["known-false"], Names(Frame(timeline, facts: facts)));

        Assert.Empty(Frame(timeline, inCombat: false));   // 这一场结束（脱战）

        // run 之后它回到"没有值"。关键：不是变成了 false——`Equal false` 也必须不成立，
        // 否则就是把"作废"实现成了"清值不清标记"，同一个 bug 只是换了个更隐蔽的形状。
        Assert.False(facts.TryGetFact("gate.open", out _));
        Assert.False(facts.TryGet("gate.open", out _));   // ACR 读回自己报过的事实走同一条判定
        Assert.Equal(TimelineTruth.Unknown, EvaluateOnAFrame(FactEquals("gate.open", false), facts: facts));
        Assert.Equal(TimelineTruth.Unknown, EvaluateOnAFrame(FactEquals("gate.open", true), facts: facts));
        Assert.Empty(Frame(timeline, facts: facts));      // 新的一场：wait 重新等条件成立

        // 新的一场里再报一次 false：它重新是已知假。
        facts.SetFact("gate.open", SettingValue.FromBool(false));
        Assert.Equal(["known-false"], Names(Frame(timeline, facts: facts)));
    }

    [Fact]
    public void TextRotationFactSupportsStringComparisonInTimelineConditionsAndInvalidatesAcrossRuns()
    {
        var (timeline, facts) = LoadedWithFacts(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(new TimelineFactCondition(
                    "bard.active_song",
                    TimelineCompareOperator.Equal,
                    TimelineValue.FromUtf8String("wm"))),
                Action(new NamedCommandInvocationAction("wm-matched"))
            ]),
            new RotationFactDeclaration("bard.active_song", RotationFactKind.Text));

        Assert.Empty(Frame(timeline, facts: facts));

        facts.SetFact("bard.active_song", SettingValue.FromText("mb"));
        Assert.Empty(Frame(timeline, facts: facts));

        facts.SetFact("bard.active_song", SettingValue.FromText("wm"));
        Assert.True(facts.TryGetFact("bard.active_song", out var stored));
        Assert.Equal(TimelineValueKind.Utf8String, stored.Kind);
        Assert.Equal("wm", stored.Utf8String);
        Assert.Equal(["wm-matched"], Names(Frame(timeline, facts: facts)));

        Assert.Empty(Frame(timeline, inCombat: false));
        Assert.False(facts.TryGetFact("bard.active_song", out _));
    }

    // ───────────── target 三条事实：缺失 ≠ 空，而这条区分落在哪一层 ─────────────
    //
    // `PartyCount` / `HostileCount` / `EntityExists` 读的是帧上的 `Party` / `Entities` 分区。
    // `CombatFrame` 的契约写明"帧上没有分区可用性：集合为空即确实为空"
    // （src/AEAssist4.CombatRoutine.Contracts/CombatFrame/CombatFrame.cs:5），发布器也只在
    // 全部分区都拷成功时才发布帧（Targeting/CombatFramePublisher.cs:114-125）；来源"没报告这个
    // 分区"的表达方式是 `TryCopy*` 返回 false，而它的后果是整帧不发布（测试侧的口径见
    // test/AEAssist4.Simulation/AGENTS.md 约定 6："空集合会被读成'确实没有'，那是另一个事实"）。
    // 两条一起看：这一层没有"缺失"可读，空集合只可能是"确实为空"。下面两条各钉一个方向。

    [Fact]
    public void AReportedEmptyPartitionSatisfiesAWaitOnZero()
    {
        // 方向一：报告了、确实为空 ⇒ 0。这是"现在没有敌人"的正常路径，wait 必须通过。
        // 把空集合读成 Unknown 会让这类 wait 永远不通过——比求值成 0 更糟。
        _harness.Entities.Clear();
        _harness.Party.Clear();

        var timeline = Loaded(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(Target(TimelineTargetFact.HostileCount, 0)),
                new TimelineWaitNode(Target(TimelineTargetFact.PartyCount, 0)),
                new TimelineWaitNode(Target(TimelineTargetFact.EntityExists, 0, objectId: 7)),
                Action(new NamedCommandInvocationAction("empty-is-a-fact"))
            ]));

        Assert.Equal(["empty-is-a-fact"], Names(Frame(timeline)));
    }

    [Fact]
    public void AnUnreportedPartitionPublishesNoFrameSoAWaitOnZeroNeverPasses()
    {
        // 方向二：来源没报告分区 ⇒ 整帧不发布 ⇒ 时间轴这一帧根本不被 Tick，条件一次都不求值，
        // wait 也就无从通过。这比"求值成 Unknown"更强，而且是这一层唯一能表达"缺失"的地方。
        var timeline = Loaded(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(Target(TimelineTargetFact.HostileCount, 0)),
                Action(new NamedCommandInvocationAction("never"))
            ]));
        var publisher = new CombatFramePublisher(new UnreportedEntityPartitionSource(), new TargetMemory());

        for (var frame = 0; frame < 3; frame++)
        {
            var ticks = 0;
            Assert.False(publisher.TryPublish(value => { ticks++; timeline.Tick(value); }));
            Assert.Equal(0, ticks);
        }

        Assert.Equal(3, publisher.Diagnostics.SkippedSourceFault);
        Assert.True(timeline.DrainDispatched().IsEmpty);
    }

    // 量谱条件按"不透明字段名"求值：空白字段名、未注册字段、或帧上没有量谱时都必须是 Unknown，
    // 绝不能算成 0 —— `Equal 0` 会当场成立，等于让整份时间轴在没量谱的职业上乱触发。
    [Theory]
    [InlineData("")]
    [InlineData("SoulVoice")]
    [InlineData("Repertoire")]
    [InlineData("NoSuchField")]
    public void AJobGaugeConditionWithoutAGaugeIsUnknownNotFalse(string field) =>
        Assert.Equal(TimelineTruth.Unknown, EvaluateOnAFrame(
            new TimelineJobGaugeCondition(field, TimelineCompareOperator.Equal, 0)));

    [Fact]
    public void AnUndefinedIntegerCompareOperatorIsUnknownNotFalse() =>
        Assert.Equal(TimelineTruth.Unknown, EvaluateOnAFrame(
            new TimelineCompareCondition(TimelineFactKind.PlayerCurrentHp, (TimelineCompareOperator)200, 100)));

    [Fact]
    public void LeavingCombatResetsTheRunSoTheNextPullStartsFromTheRoot()
    {
        var timeline = Loaded(
            new TimelineSequenceNode(
            [
                new TimelineWaitNode(new TimelineEncounterCondition(TimelineEncounterFact.InCombat, TimelineCompareOperator.Equal, 1)),
                Action(new NamedCommandInvocationAction("pull"))
            ]));

        Assert.Equal(["pull"], Names(Frame(timeline)));
        Assert.Empty(Frame(timeline));

        Assert.Empty(Frame(timeline, inCombat: false));
        Assert.Equal(["pull"], Names(Frame(timeline)));
    }

    [Fact]
    public void NothingRunsBeforeCombatStarts()
    {
        var timeline = Loaded(Action(new NamedCommandInvocationAction("early")));

        Assert.Empty(Frame(timeline, inCombat: false));
        Assert.Equal(["early"], Names(Frame(timeline)));
    }

    [Fact]
    public void PublishRejectsStaleOwnerAndOverCapacity()
    {
        var owner = PackageSessionKey.Create("timeline");
        var interpreter = new TimelineInterpreter();
        var publication = new TimelinePublication(owner, Action(new NamedCommandInvocationAction("x")), []);

        Assert.Equal(TimelineRejectionReason.StaleOwner, interpreter.Publish(publication, PackageSessionKey.Create("other")));

        var tiny = new TimelineInterpreter(nodeCapacity: 1);
        var twoSteps = new TimelinePublication(owner, new TimelineSequenceNode([Action(new NamedCommandInvocationAction("a")), Action(new NamedCommandInvocationAction("b"))]), []);
        Assert.Equal(TimelineRejectionReason.CapacityExceeded, tiny.Publish(twoSteps, owner));
    }

    [Fact]
    public void ARejectedPublishLeavesThePreviousTimelineIntact()
    {
        // "整次拒绝、不留半成品"在树模型里是结构性的：编译全部通过之后才覆盖节点树与状态。
        var owner = PackageSessionKey.Create("timeline");
        var interpreter = new TimelineInterpreter();
        // 每帧都会派发一次的形状，这样"换没换掉"一眼能看出来。
        var good = new TimelinePublication(owner,
            new TimelineLoopNode(0, [new TimelineWaitNode(new TimelineConstantCondition(TimelineTruth.True)), Action(new NamedCommandInvocationAction("good"))]), []);
        Assert.Equal(TimelineRejectionReason.None, interpreter.Publish(good, owner));
        Assert.Equal(["good"], Names(Frame(interpreter)));

        Assert.Equal(TimelineRejectionReason.InvalidValue, interpreter.Publish(new TimelinePublication(owner, new TimelineSequenceNode([]), []), owner));

        // 坏发布被拒之后，跑的还是上一份。
        Assert.Equal(["good"], Names(Frame(interpreter)));
    }

    [Fact]
    public void PublishRejectsWritingAnUndeclaredVariableName()
    {
        // 手搓的发布（绕过了加载器）写一个没声明过的变量名必须当场拒：那张变量表经
        // RotationFactStore.TryGet 是对 ACR 可读的，放进去等于凭空给 ACR 造一个变量。
        var owner = PackageSessionKey.Create("timeline");
        var interpreter = new TimelineInterpreter();

        Assert.Equal(TimelineRejectionReason.InvalidValue, interpreter.Publish(
            new TimelinePublication(owner, Action(new TimelineVariableMutationAction("undeclared", TimelineValue.FromBool(true))), []), owner));
        Assert.Equal(TimelineRejectionReason.None, interpreter.Publish(
            new TimelinePublication(owner, Action(new TimelineVariableMutationAction("declared", TimelineValue.FromBool(true))),
                [new("declared", TimelineValueKind.Bool, TimelineValue.FromBool(false))]), owner));
    }

    [Fact]
    public void CapacityOverflowIsReportedAsCapacityExceededNotInvalidValue()
    {
        // 规模超限走的是编译期早停（顶到上限就不再把树摊平），但拒绝原因仍要和"形状非法"分开。
        var owner = PackageSessionKey.Create("timeline");

        var tooManyActions = new TimelineInterpreter(actionCapacity: 1);
        Assert.Equal(TimelineRejectionReason.CapacityExceeded, tooManyActions.Publish(
            new TimelinePublication(owner, new TimelineActionNode([new NamedCommandInvocationAction("a"), new NamedCommandInvocationAction("b")]), []), owner));

        var tooManyNodes = new TimelineInterpreter(nodeCapacity: 2);
        Assert.Equal(TimelineRejectionReason.CapacityExceeded, tooManyNodes.Publish(
            new TimelinePublication(owner, new TimelineSequenceNode([Action(new NamedCommandInvocationAction("a")), Action(new NamedCommandInvocationAction("b"))]), []), owner));
    }

    [Fact]
    public void PublishRejectsStructuralNonsense()
    {
        var owner = PackageSessionKey.Create("timeline");
        var interpreter = new TimelineInterpreter();

        AssertRejected(interpreter, owner, new TimelineLoopNode(0, [Action(new NamedCommandInvocationAction("spin"))]));   // 无限循环没有让步点
        AssertRejected(interpreter, owner, new TimelineSequenceNode([]));                                                    // 空子节点
        AssertRejected(interpreter, owner, new TimelineLoopNode(-1, [Action(new NamedCommandInvocationAction("x"))]));       // 负次数
        AssertRejected(interpreter, owner, new TimelineDelayNode(-1));                                                       // 负延迟
        AssertRejected(interpreter, owner, new TimelineActionNode([]));                                                      // 没有动作
    }

    [Fact]
    public void PublishRejectsVariableKindMismatchAndDuplicates()
    {
        var owner = PackageSessionKey.Create("timeline");
        var interpreter = new TimelineInterpreter();
        var root = Action(new NamedCommandInvocationAction("x"));

        Assert.Equal(TimelineRejectionReason.InvalidValue, interpreter.Publish(
            new TimelinePublication(owner, root, [new("count", TimelineValueKind.Int64, TimelineValue.FromBool(true))]), owner));
        Assert.Equal(TimelineRejectionReason.InvalidValue, interpreter.Publish(
            new TimelinePublication(owner, root,
            [
                new("dup", TimelineValueKind.Bool, TimelineValue.FromBool(false)),
                new("dup", TimelineValueKind.Bool, TimelineValue.FromBool(true))
            ]), owner));
    }

    // ─────────────────────────── 夹具 ───────────────────────────

    private static void AssertRejected(TimelineInterpreter interpreter, PackageSessionKey owner, TimelineNode root) =>
        Assert.Equal(TimelineRejectionReason.InvalidValue, interpreter.Publish(new TimelinePublication(owner, root, []), owner));

    private static TimelineActionNode Action(TimelineTriggerAction action) => new([action]);

    // 用 TerritoryId 当那个"可随手开关"的条件：它和"这一帧算不算战斗相关"没有耦合，
    // 而 InCombat 两者都占——拿它当条件会让"让条件成立"顺手把整个 run 复位掉。
    private static TimelineCondition Territory(uint territoryId) =>
        new TimelineEncounterCondition(TimelineEncounterFact.TerritoryId, TimelineCompareOperator.Equal, territoryId);

    private static string[] Names(IReadOnlyList<TimelineTriggerAction> actions) =>
        actions.OfType<NamedCommandInvocationAction>().Select(action => action.Name).ToArray();

    // target 条件：这一族测试问的都是"等于多少"，运算符固定写 Equal 免得淹没重点。
    private static TimelineCondition Target(TimelineTargetFact fact, long value, ulong objectId = 0) =>
        new TimelineTargetCondition(fact, TimelineCompareOperator.Equal, value, objectId);

    // 命名事实条件同理：只问等于真还是等于假。
    private static TimelineCondition FactEquals(string name, bool value) =>
        new TimelineFactCondition(name, TimelineCompareOperator.Equal, TimelineValue.FromBool(value));

    // 解释器 + 真 `RotationFactStore` 成对创建：store 的可见性判据挂在解释器当前 run 的 generation 上，
    // 生产里 `RotationManager` 收到的正是容器里那个 `TimelineInterpreter` 单例（RotationManager.cs:33 的注释
    // 写明它握着解释器就是为了这条链），所以这两者必须是同一份。
    private static (TimelineInterpreter Interpreter, RotationFactStore Facts) LoadedWithFacts(
        TimelineNode root,
        params RotationFactDeclaration[] declarations)
    {
        var owner = PackageSessionKey.Create("timeline-facts");
        var interpreter = new TimelineInterpreter();
        Assert.Equal(TimelineRejectionReason.None, interpreter.Publish(new TimelinePublication(owner, root, []), owner));
        return (interpreter, new RotationFactStore(declarations, interpreter));
    }

    // 在真帧上直接求值（不经解释器）：`Evaluate` 是公开纯函数，而"枚举里没有的成员"这种条件会被
    // `Validate` 的 `Enum.IsDefined` 整条拒掉，只有直接调它才造得出来。
    private TimelineTruth EvaluateOnAFrame(TimelineCondition condition, IReadOnlyDictionary<string, TimelineValue>? variables = null, ITimelineFactSource? facts = null)
    {
        var truth = TimelineTruth.False;
        Assert.True(_harness.Publish(frame => truth = TimelineConditionEvaluator.Evaluate(condition, frame, variables, facts)));
        return truth;
    }

    // 只把"实体分区没报告"这一件事做出来的来源：玩家照常可读（玩家缺失会走另一条跳帧路径，
    // 那是另一回事），实体分区的 `TryCopyEntities` 明确报 false。
    private sealed class UnreportedEntityPartitionSource : ICombatFrameSnapshotSource
    {
        public long MonotonicTimeMs => 100;
        public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, 1, 1);
        public PlayerSnapshot? ReadPlayer() => new(1, JobId.Bard, 100, default, 0, 100, 100, 10_000, 10_000, IsDead: false, InCombat: true);
        public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count) { count = 0; return false; }
        public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) { count = 0; return true; }
        public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) { count = 0; return true; }
        public int CopyEvents(long startExclusiveMs, long endInclusiveMs, Span<CombatEvent> destination, out EventLoss loss) { loss = new(EventLossKind.Complete, null); return 0; }
    }

    private TimelineInterpreter Loaded(TimelineNode root, params TimelineVariableDefinition[] variables)
    {
        var owner = PackageSessionKey.Create("timeline");
        var interpreter = new TimelineInterpreter();
        Assert.Equal(TimelineRejectionReason.None, interpreter.Publish(new TimelinePublication(owner, root, variables), owner));
        return interpreter;
    }

    // 一帧：摆好这一帧的事实，推进解释器，取走派发的动作。
    private sealed class StubFacts : ITimelineFactSource
    {
        public Dictionary<string, TimelineValue> Values { get; } = new(StringComparer.Ordinal);
        public bool TryGetFact(string name, out TimelineValue value) => Values.TryGetValue(name, out value);
    }

    private IReadOnlyList<TimelineTriggerAction> Frame(TimelineInterpreter interpreter, bool inCombat = true, long nowMs = 100, uint territoryId = 1, IReadOnlyList<CombatEvent>? events = null, ITimelineFactSource? facts = null)
    {
        _harness.NowMs = nowMs;
        _harness.Encounter = new EncounterSnapshot(inCombat, 10_000, null, territoryId, 1, DutyState.InProgress, 1, false, true, false, 100);
        _harness.Events.Clear();
        if (events is not null)
            _harness.Events.AddRange(events);

        IReadOnlyList<TimelineTriggerAction> dispatched = [];
        Assert.True(_harness.Publish(frame =>
        {
            interpreter.Tick(frame, facts);
            dispatched = interpreter.DrainDispatched().ToArray();
        }));
        return dispatched;
    }
}
