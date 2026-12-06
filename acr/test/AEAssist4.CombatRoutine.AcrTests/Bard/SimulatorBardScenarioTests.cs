using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
// 逐类型别名：不引入整个 MemApi 命名空间，否则其 ActionKind 会与契约侧同名枚举打架。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
// 动作 id 的唯一来源：AI 诗人包的 catalog（模拟器里只有这一个 ACR 包）。
using BardActions = AEAssist.ACR.BardAI.Valuation.BardActions;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Windows;
using AEAssist4.Framework.Services;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.CombatRoutine.Tests;

// 模拟器与诗人包接起来之后的场景门禁：跑道铺法、事件确认链、无头 `--combat-run` 的属性。
// 与 `ProductionAcceptanceTests` 同一个 collection：那条无头 `--combat-run` 走 `CoreEntry.Initialize`
// → `App.Initialize` → `CoreLogger.SetDalamudLog`（`App.cs:42`），会覆盖进程级的 Dalamud 双写目标，
// 而 `ProductionAcceptanceTests` 有两条测试正靠那个目标断言日志原文；不同 collection 默认并行，撞上就是假红。
[Collection("CoreLogger Dalamud sink")]
public sealed class SimulatorBardScenarioTests
{
    // 真实适配器的事件来源在单测里建不起来（要真的 ActionManager），但模拟器用的是同一套契约形状：
    // 动作序号推进 = 用掉了一个动作。这里验证"提交 → 下一帧序号事件 → 确认"整条链真的通，而不是一路等到超时。
    [Fact]
    public void SimulatorActionSourceConfirmsSubmittedAttemptThroughItsSequenceEvent()
    {
        var controller = new BardScenarioController();
        controller.Select(BardSimulatorScenario.SingleTarget);
        controller.World.Declare(SubmittedSpec);
        var scheduler = new CombatScheduler();
        var host = new SequenceHost(controller);
        var publisher = new CombatFramePublisher(controller.World, new TargetMemory(), eventCapacity: 16);
        var rotation = new SingleShotRotation();

        // 第一帧：还没有动作，序号没推进 → 空事件批；本帧提交一发 oGCD。
        Assert.True(publisher.TryPublish(frame => scheduler.ExecuteFrame(frame, OpenState(100), host, rotation, true, false)));
        Assert.Single(scheduler.Attempts);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[0].State);

        // 第二帧：TryUseAction 已经像游戏那样推进了序号，事件批给出 RequestAccepted，attempt 应当被确认。
        Assert.True(publisher.TryPublish(frame => scheduler.ExecuteFrame(frame, OpenState(200), host, null, true, false)));
        Assert.Equal(ActionAttemptState.Confirmed, scheduler.Attempts[0].State);
    }

    // CopyEvents 在"本帧要不要跳帧"之前就会被调用。如果来源在那时就消费掉事件，
    // 一次来源抖动就能永久丢掉一次动作确认——attempt 只能等超时，plan 步骤跟着失败。
    [Fact]
    public void ActionEventSurvivesAFrameThatGetsSkipped()
    {
        var controller = new BardScenarioController();
        controller.Select(BardSimulatorScenario.SingleTarget);
        controller.World.Declare(SubmittedSpec);
        var scheduler = new CombatScheduler();
        var host = new SequenceHost(controller);
        var publisher = new CombatFramePublisher(controller.World, new TargetMemory(), eventCapacity: 16);

        Assert.True(publisher.TryPublish(frame => scheduler.ExecuteFrame(frame, OpenState(100), host, new SingleShotRotation(), true, false)));
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[0].State);

        // 这一帧来源整体丢失 → 整帧跳过（回调不执行），事件只是被读到了不算送达。
        controller.Select(BardSimulatorScenario.SourceLoss);
        Assert.False(publisher.TryPublish(frame => scheduler.ExecuteFrame(frame, OpenState(200), host, null, true, false)));

        // 来源恢复后同一个事件重发，attempt 才能被确认。恢复的这一帧不再提交动作（rotation 为 null），
        // 所以不必重新声明规格——事件是上一帧存下来还没送达的那一个。
        controller.Select(BardSimulatorScenario.SingleTarget);
        Assert.True(publisher.TryPublish(frame => scheduler.ExecuteFrame(frame, OpenState(300), host, null, true, false)));
        Assert.Equal(ActionAttemptState.Confirmed, scheduler.Attempts[0].State);
    }

    private const uint SubmittedActionId = 20;

    // actorId 用 1，与模拟器的玩家 ObjectId 对齐——事件按 actor 匹配 attempt，对不上就不会确认。
    private static ExecutionHostState OpenState(long nowMs)
        => new(nowMs, 1, 1000, 2500, 0, false, 2, GcdCycle: 1, AllowTripleWeave: false, WeaveLockBudgetMs: 600);

    // 合成动作 20：这两个用例只关心"提交 → 序号事件 → 确认"这条链，不关心打的是哪个技能。
    // 但它必须进表——表里没有的动作打不出去是设计（"表里少一条当场看得见"），所以由测试自己声明：
    // 测试在这里扮演的就是环境。
    private static readonly SimulatedActionSpec SubmittedSpec = SimulatedActionSpec.Gcd(SubmittedActionId);

    private sealed class SequenceHost(BardScenarioController controller) : IActionExecutionHost
    {
        public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame)
            => new(ContractErrorCode.None, SubmittedActionId, ResolvedActionTarget.ForObjectId(7));
        public ContractErrorCode ValidateLive(ActionIntent intent, uint actualId, ResolvedActionTarget target)
            => ContractErrorCode.None;
        // 交回真正的模拟器执行：世界像游戏一样推进动作序号，并把这一发记进复唱。
        public bool Request(ActionIntent intent, uint actualId, ResolvedActionTarget target)
            => controller.World.TryUseAction(actualId, AEAssist4.Framework.MemApi.ActionKind.Action, target).Succeeded;
    }

    // 只给一次意图：第二帧必须什么都不提交，否则会多出一发 attempt 干扰断言。
    private sealed class SingleShotRotation : IRotationCallbackHost
    {
        private bool _spent;
        public string Name => "test";
        public string Author => "test";
        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new("resolver", ResolverLane.Ogcd)];
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        {
            if (_spent)
                return ResolverResult.NoDecision;
            _spent = true;
            return ResolverResult.Execute(new ActionIntent(new($"action-{SubmittedActionId}"), ActionKind.Ogcd, ActionLane.Ogcd, AEAssist4.CombatRoutine.Contracts.ActionTarget.Self, Source: "test"));
        }
        public PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation) => PlanStepResult.Wait;
        public LifecycleNoticeResult OnEnter() => LifecycleNoticeResult.Success;
        public LifecycleNoticeResult OnExit() => LifecycleNoticeResult.Success;
        public void OnUpdate(ICombatFrame frame, long epoch) { }
        public void OnExecutionEvent(ExecutionEvent value, ICombatFrame frame) { }
        public void Dispose() { }
    }

    // "开场爆发之后"：起手那几发刚过去 20 秒，歌已经唱起来。钉的是世界真能铺成战斗中段——五发都报未就绪，
    // 且剩余复唱正好是"总时长减 20 秒"，不是笼统地"都不可用"（否则"打完爆发"与"打完爆发 20 秒后"分不出来）。
    [Fact]
    public void PostOpenerScenarioParksTheBurstAbilitiesOnRecast()
    {
        var controller = new BardScenarioController();
        controller.Select(BardSimulatorScenario.PostOpener);
        var world = controller.World;

        Assert.False(world.IsReady(BardActions.Of(BardAction.RagingStrikes).CanonicalId));
        Assert.False(world.IsReady(BardActions.Of(BardAction.BattleVoice).CanonicalId));
        Assert.False(world.IsReady(BardActions.Of(BardAction.RadiantFinale).CanonicalId));
        Assert.False(world.IsReady(BardActions.Of(BardAction.Barrage).CanonicalId));
        // 前三条在技能表里的复唱都是 120 秒、Radiant Finale 是 110 秒，已过去 20 秒 → 分别还剩 100/90 秒。
        // 有限值断言（不是"读不到"那种默认值）：铺进去的已过去量真被读了出来。
        Assert.Equal(100_000f, world.GetCooldownMs(BardActions.Of(BardAction.RagingStrikes).CanonicalId));
        Assert.Equal(100_000f, world.GetCooldownMs(BardActions.Of(BardAction.BattleVoice).CanonicalId));
        Assert.Equal(90_000f, world.GetCooldownMs(BardActions.Of(BardAction.RadiantFinale).CanonicalId));
        Assert.Equal(100_000f, world.GetCooldownMs(BardActions.Of(BardAction.Barrage).CanonicalId));

        // 道具的复唱是另一张表，所以要从道具那一路读回来（这正是 `PutItemOnRecast` 存在的原因）。
        // id 用真正那瓶敏捷药（49235）；总时长是共享药 spec 的 270 秒（`BardActionTable.BardPotionRecastMs`，HQ 口径），
        // 已过去 20 秒 → 还剩 250 秒。
        var potion = world.ReadItemState(MockMemApiData.DexterityPotionItemId);
        Assert.True(potion.Owned);
        Assert.True(potion.RecastActive);
        Assert.Equal(270_000f, potion.RecastTotalMs);
        Assert.Equal(250_000f, potion.RecastRemainingMs);

        // 量谱：Minuet 在生效、剩 20 秒、诗心 1 层、灵魂之声 60。`ActiveSong` 恰好与世界默认量谱相同，
        // 所以不是这条测试的证据；"这里铺过"由剩余时间（默认 30 秒）、诗心（默认 2 层）与灵魂之声（默认 80）证明。
        Assert.True(world.TryReadGauge(out var gauge));
        Assert.NotNull(gauge.Bard);              // BardGauge? 是 Nullable<BardGauge>
        var bard = gauge.Bard!.Value;
        Assert.Equal(BardSong.WanderersMinuet, bard.ActiveSong);
        Assert.Equal(20_000, bard.SongRemainingMs);
        Assert.Equal((byte)1, bard.Repertoire);
        Assert.Equal((byte)60, bard.SoulVoice);
    }

    // 技能表是环境那一份，场景能改的始终只有状态。断言写成"两个不同场景的条目数相同，且等于环境那套 + 1（药水）"，
    // 而不是拿常量去比——拿常量比的话，表跟着场景一起变也照样绿，那正是这张网要拦的。
    [Fact]
    public void ScenarioSetupCannotChangeTheActionTable()
    {
        var controller = new BardScenarioController();
        controller.Select(BardSimulatorScenario.SingleTarget);
        var declared = controller.World.DeclaredActionCount;

        controller.Select(BardSimulatorScenario.PostOpener);
        Assert.Equal(declared, controller.World.DeclaredActionCount);

        // 数目本身也钉住：环境持有那一套，外加药水那一条——模拟器替用户挑的那瓶也在环境这一侧
        //（`PotionSpec`），它不属于任何单个场景。
        Assert.Equal(BardActionTable.BardDefaults.Count + 1, declared);
        // 多出来的那一条就是它：`Owned` 为真只在"表里有、且声明成道具/药水"时才成立。
        Assert.True(controller.World.ReadItemState(MockMemApiData.DexterityPotionItemId).Owned);
    }

    [Fact]
    public void CountdownCombatAoePartyAndSourceLossAreCoherent()
    {
        var controller = new BardScenarioController();
        var world = controller.World;

        controller.Select(BardSimulatorScenario.Countdown);
        Assert.True(world.TryReadEncounter(out var countdown));
        Assert.Equal(15_000, countdown.CountdownRemainingMs);

        controller.Select(BardSimulatorScenario.SingleTarget);
        Span<EntitySnapshot> entities = stackalloc EntitySnapshot[8];
        Assert.True(world.TryCopyEntities(entities, out var singleCount));
        Assert.Equal(2, singleCount);

        controller.Select(BardSimulatorScenario.Area);
        Assert.True(world.TryCopyEntities(entities, out var areaCount));
        Assert.Equal(4, areaCount);

        controller.Select(BardSimulatorScenario.PartyUtility);
        Span<PartyMemberSnapshot> party = stackalloc PartyMemberSnapshot[8];
        Assert.True(world.TryCopyParty(party, out var partyCount));
        Assert.Equal(2, partyCount);
        Assert.Equal(35u, party[1].CurrentHp);

        controller.Select(BardSimulatorScenario.SourceLoss);
        Assert.Null(world.ReadPlayer());
        Assert.False(world.TryReadGauge(out _));
        Assert.False(world.TryReadEncounter(out _));
        Assert.False(world.TryCopyEntities(entities, out _));
    }

    // `--combat-run` 的断言必须能在没有 GPU / 没有显示的环境里跑。窗口路径（`SimulatorWindow`）只是它的一个调用方，
    // 这条测试是另一个调用方，走的是同一个 `CombatRunCheck.Verify()`——断言逻辑不允许有第二份，否则"120 秒连续推演"
    // 就有两个说法。这里没有窗口、没有 OpenGL、也没有 `GameWindow`：装配与窗口路径同源（`CoreEntry.Initialize` +
    // `SimulatorEnvironment.Apply`，见 `SimulatorWindow.OnLoad`），少掉的只有窗口本身——生产每帧链由
    // `MockFramework.TriggerFrame()` 直接驱动。1200 步 × 100ms = 120 秒，与 `--combat-run` 的步长同源（`CombatRunCheck.StepMs`）。
    [Fact]
    public void CombatRunHoldsItsRegressionBaselineWithoutAGameWindow()
    {
        var controller = new BardScenarioController();
        var host = new MockDalamudHost(controller.World);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            overrides.AddSingleton(controller.World);
            SimulatorEnvironment.Apply(overrides, controller.World);
            // 无头进程里没有 ImGui context，而生产的热键输入源每帧都要读 `ImGui.GetIO().WantTextInput`
            // （见 `DalamudKeyStateHotkeyInput.Capture`）——没有 context 时那次调用是进程级访问违例，连 catch 都走不到。
            // 替身报"什么都没按"，与窗口路径跑 `--combat-run` 时的读数一致（那条命令跑的时候也没有人按键）。
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
        });
        try
        {
            // 诗人包：`--combat-run` 跑的就是它，而 `RotationManager` 只从 ACR 根目录发现包，
            // 所以先把它铺进那个目录 `<测试输出>/bin/ACR`（由插件程序集位置推出）。铺法只有一份：
            // `PackageSessionTests.TestPackage.InstallInto`。
            var rotationManager = App.Resolve<RotationManager>();
            PackageSessionTests.TestPackage.FromAi().InstallInto(rotationManager.AcrRootDirectory, "BardAI");
            controller.Attach(rotationManager, App.Resolve<IRotationUiService>(), App.Resolve<IBindingDispatcher>());
            controller.Select(BardSimulatorScenario.SingleTarget);

            var check = new CombatRunCheck(controller.World, controller, host.MockFramework);

            check.Seed();
            // 跑道把玩家铺成 `CombatRunLevel`（100 级），而计数基线（oGCD 28 / 动作 17 种）只在这一级成立：
            // 92 级的 heartbreak-shot 在默认的 90 级是锁着的，少铺这一级就会稳定读成 oGCD 18 / 动作 15 种。
            // 这条钉住基线的前提，别让"世界的默认等级从 90 改成别的"悄悄改掉那组数字却没人知道为什么。
            Assert.Equal(BardScenarioController.CombatRunLevel, controller.World.ReadPlayer()?.Level);
            // 每步只调 `ObserveAndAdvance`：这一步要推几次生产管线是 `CombatRunCheck` 自己的定义
            // （`EvaluationsPerStep`），窗口路径也走它。额外的 `TriggerFrame` 会变成"一步"的第二个定义，
            // 且跟着窗口循环的 update:render 比值走。
            const int steps = 1200;
            var framesBefore = host.MockFramework.FrameCount;
            for (var step = 0; step < steps; step++)
            {
                if (check.ObserveAndAdvance(CombatRunCheck.StepMs)) break;
            }

            // 跑满必须发生在上面那圈之外——`Verify` 在跑满那一步内部执行，断言失败会带出 `--combat-run:`
            // 前缀的实测值。这条测试不复制那些数字：计数基线只有 `CombatRunCheck.Verify` 一份。
            Assert.Contains("推演 120000ms", check.Summary, StringComparison.Ordinal);

            // 无头这条路不落盘：逐发轨迹是 `--combat-run` 窗口路径的产物，判据不该依赖磁盘。
            Assert.Null(check.TracePath);

            // 120 秒里没有一格 GCD 空转（实测：48 发，相邻间隔 47 个全部 2500ms）。这一句不复述 `Verify` 的基线：
            // 四个计数只回答"一共打了几发"，隔一格发一发只要凑得上总数照样绿；"有没有漏拍"只有逐对比较才答得了。
            Assert.Contains("空掉一格的次数 0", check.Summary, StringComparison.Ordinal);

            // 这条断言管的是整场总数：它读 `host.MockFramework`——这个测试自己造的那个宿主——所以钉得住"整段推演一共推了多少帧"，
            // 但看不见窗口进程里那个 `MockFramework`：窗口若在自己的每帧钩子里补推一次，这个计数纹丝不动。
            // "两步之间有没有人插队"由 `CombatRunCheck.ObserveAndAdvance` 入口的对账挡（`CombatRunCheck.cs:215-221`）。
            var frames = host.MockFramework.FrameCount - framesBefore;
            var expected = steps * CombatRunCheck.EvaluationsPerStep;
            Assert.True(frames == expected,
                $"推演一共推了 {frames} 帧，期望 {steps} 步 × {CombatRunCheck.EvaluationsPerStep} 次 = {expected} 次。" +
                "这是**整场总数**（读的是本测试自己造的那个宿主）：对不上说明共享的 `ObserveAndAdvance` 每步推的"
                + "次数被改了，或者推演没跑满步数。**它看不见窗口进程里那个 `MockFramework`**——"
                + "『窗口在自己的每帧钩子里又补推一次』由 `CombatRunCheck.ObserveAndAdvance` 入口的对账负责"
                + "（`CombatRunCheck.cs:215-221`）。这个次数就是 `CombatRunCheck.Verify` 那四个计数基线的定义："
                + "改了它，基线与文档里关于推演形状的说法必须一起改（每步少于两次会真的改基线，两次及以上读数饱和）。");
        }
        finally
        {
            core.Dispose();
            JobPacks.RegisterAll();
        }
    }

    [Fact]
    public void BardFallsBackToSingleTargetAndResumesAoeWhenTheFrameworkSwitchIsReenabled()
    {
        using var directory = new TemporaryDirectory();
        var controller = new BardScenarioController();
        controller.SetupCombatRun();
        var world = controller.World;
        world.SetGauge(new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.WanderersMinuet, 40_000, 3, 100,
            BardCoda.Wanderer, BardCoda.None, BardCoda.None)));
        var host = new MockDalamudHost(world, directory.Path);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            SimulatorEnvironment.Apply(overrides, world);
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
        });
        try
        {
            var manager = App.Resolve<RotationManager>();
            PackageSessionTests.TestPackage.FromAi().InstallInto(manager.AcrRootDirectory, "BardAI");
            controller.Attach(manager, App.Resolve<IRotationUiService>(), App.Resolve<IBindingDispatcher>());
            Assert.True(manager.SelectRotationByKey("AEAssist.ACR.BardAI::ai.bard"));
            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsAoeEnabled = false;
            combat.IsEnabled = true;
            Advance(10_000);

            var attempts = combat.Snapshot.Attempts;
            Assert.Contains(attempts, a => a.ActualId is 16495 or 7409);
            Assert.DoesNotContain(attempts, a => a.ActualId is 16496 or 25784 or 36976 or 36977 or 25783 or 16494 or 117 or 7404);

            combat.IsAoeEnabled = true;
            Advance(15_000);
            Assert.Contains(combat.Snapshot.Attempts, a => a.ActualId is 16496 or 7404);
        }
        finally
        {
            core.Dispose();
            JobPacks.RegisterAll();
        }

        void Advance(int durationMs)
        {
            for (var elapsed = 0; elapsed < durationMs; elapsed += 100)
            {
                world.Advance(100);
                host.MockFramework.TriggerFrame();
                host.MockFramework.TriggerFrame();
            }
        }
    }

    // 无头环境没有键盘、也没有 ImGui context。它替代的是每帧要问一次 ImGui 的生产输入源
    // （`DalamudKeyStateHotkeyInput.Capture` 里那一句 `ImGui.GetIO().WantTextInput`）——生产链其余部分一个字没换。
    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> EmptyKeys = [];

        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(IsFocused: true, IsTyping: false, IsPaused: isPaused, InCombat: inCombat,
                PressedKeys: EmptyKeys, Control: false, Shift: false, Alt: false);
    }
}
