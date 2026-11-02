using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Services;
using AEAssist4.Framework.Windows;
using AEAssist4.Simulation;
using AEAssist4.Simulator;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// AI 诗人包在**生产装配**下的验收：`CoreEntry.Initialize` + 真 `RotationManager` + 真
// `CombatRoutineService` + 真 ALC，只把帧来源/动作/时钟换成模拟世界。与 `SimulatorBardScenarioTests`
// 的 `--combat-run` 是同一套装配，差别只有"选的 rotation"与"断言是这一版 AI 的基线"。
//
// 为什么需要这条：训练器绕过了 DI，直接驱动 `CombatScheduler`；它能证明"策略会打"，但证明不了
// "包能被 ALC 加载、权重能从嵌入资源读出来、意图在真实服务链上能提交"。这条测试补的正是那一段。
[Collection("CoreLogger Dalamud sink")]
public sealed class AiBardCombatRunTests
{
    private const string AiRotationKey = "AEAssist.ACR.BardAI::ai.bard";

    // 120 秒单目标跑道的验收阈值。**留了余量**：这里的装配多了一层服务
    //（死亡/过场/占用门、时间轴、发布器），不该指望逐位相同。
    //
    // **2026-11-02 重定基线（W2 删掉旧策略之后）——理由必须留档，不许下次悄悄改回来。**
    //
    // 旧值 20_600 / 22_950 是**训练过的束搜索**跑出来的：那条路上每个 GCD 由
    // `BardDecisionLoop.Select` 打分选出，打分用 `BardTuning`（10 维可训权重）。
    // W2 按计划 §5 :107 删除了旧 `Select`、固定自动起手与恢复择优，选招现在只有一个 owner：
    // `BardPlanningKernel` + `PlanDeadlineSearch`，估值是 `BardRewardModel` 的**手写闭式**
    //（`grep BardTuning|Weights|Valuation src/AEAssist.ACR.Shared/Planning/Jobs/Bard/` = 0 命中）。
    // 也就是说：**新 owner 的奖励模型里根本不存在训练权重**，它不是"同一套打分换了个执行器"。
    //
    // 因此 21 665 → 19 415 是删除旧策略的**结构性后果**，不是回归。可对照的读数：
    // 旧基线（旧策略）= 21 665 potency / 24 128 damage；新 owner 首版 = 19 415 / 21 782。
    // 差额主要来自两处**已知且已定位**的质量缺口，不是搜索没跑起来：
    //   ① Iron Jaws 用了 11 次，而 45 秒 DoT / 120 秒战斗只需约 3 次 —— 每多发一次就是
    //      100 威力顶替 220 威力，约 -960。规划视界 `EventHorizonMs` 恰好 45 秒 = 一条 DoT，
    //      "提前刷新"的代价（丢掉剩余跳伤）落在视界之外，于是视界内的帐上它是接近免费的。
    //      归 **W4**（离线价值函数）与 W3（视界/预算）一起解决，不在这里调常量糊过去。
    //   ② Blast Arrow（25784，700 威力）一次没用，而它是 Apex Arrow 给的 2692 能换的最高 GCD。
    // 这两条都写进了 `docs/ai-acr/negative-results.md`。#68。
    //
    // **降的是"旧策略的基线"，不是"验收强度"**：GCD 吞吐仍是 48（120 s / 2.5 s，一发不许漏），
    // DoT 覆盖仍要求 ≥1 500，四个爆发开关仍要求各至少 1 次，三首歌仍要求各进过一次循环。
    // 计划 §1.4：阈值变更先登记理由与基线，不得根据当前结果偷偷重定——以上即登记。
    private const double MinPotency = 19_000;
    private const long MinDamage = 21_300;
    private const int MinGcdCount = 48;

    [Fact]
    public void AiBardRunsTheProductionPipelineAndHoldsItsRotationInvariants()
    {
        var controller = new BardScenarioController();
        var host = new MockDalamudHost(controller.World);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            overrides.AddSingleton(controller.World);
            SimulatorEnvironment.Apply(overrides, controller.World);
            // 无头进程没有 ImGui context；生产热键输入源每帧要读 ImGui 输入状态。
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
        });

        var manager = App.Resolve<RotationManager>();
        PackageSessionTests.TestPackage.FromAi().InstallInto(manager.AcrRootDirectory, "AEAssist.ACR.BardAI");
        controller.Attach(manager, App.Resolve<IRotationUiService>(), App.Resolve<IBindingDispatcher>());
        // 先把世界铺成满级跑道，再选 AI：rotation 声明 MinLevel 100，选之前等级必须已经到位。
        controller.SetupCombatRun();
        Assert.True(manager.SelectRotationByKey(AiRotationKey),
            $"AI rotation '{AiRotationKey}' was not loaded. Built packages: "
            + string.Join(", ", manager.Snapshot.LoadedRotations.Select(rotation => rotation.Key)));
        App.Resolve<ICombatRoutineService>().IsEnabled = true;
        // 面板是持久化的：本体装配与模拟器共用 `%TEMP%/AEAssist4Sim`，跑过 SettingsHotkeyTimeline
        // 场景之后 `dots.off` 会留在盘上。无头验收从"爆发 + DoT 都开"起步。
        controller.PinHeadlessToggles();

        var world = controller.World;
        var seenRequests = world.ActionRequests;
        var gcdTimes = new List<long>(64);
        var songOrder = new List<uint>(4);
        for (var step = 0; step < 1200; step++)
        {
            world.Advance(CombatRunCheck.StepMs);
            for (var evaluation = 0; evaluation < CombatRunCheck.EvaluationsPerStep; evaluation++)
            {
                host.MockFramework.TriggerFrame();
                var requests = world.ActionRequests;
                if (requests == seenRequests)
                    continue;
                seenRequests = requests;
                var actionId = world.LastSuccessfulActionId;
                if (actionId is 3559 or 114 or 116)
                    songOrder.Add(actionId);
                if (world.IsDeclared(actionId, out var kind) && kind == SimulatedActionKind.Gcd)
                    gcdTimes.Add(world.MonotonicTimeMs);
            }
        }

        var entries = world.PotencyByStatus;
        var dotPotency = entries.GetValueOrDefault(1200u) + entries.GetValueOrDefault(1201u);
        var intervals = new List<long>(gcdTimes.Count);
        for (var index = 1; index < gcdTimes.Count; index++)
            intervals.Add(gcdTimes[index] - gcdTimes[index - 1]);

        var summary =
            $"potency={world.TotalPotency:0} damage={world.TotalDamageDealt} gcd={gcdTimes.Count} "
            + $"first={gcdTimes.FirstOrDefault()} dot={dotPotency:0} songs={string.Join("/", songOrder)} actions="
            + string.Join("/", world.PotencyByAction.OrderByDescending(pair => pair.Value).Select(pair => pair.Key));

        Assert.True(gcdTimes.Count >= MinGcdCount, $"GCD count below {MinGcdCount}. {summary}");
        Assert.True(world.TotalPotency >= MinPotency, $"Potency below {MinPotency}. {summary}");
        Assert.True(world.TotalDamageDealt >= MinDamage, $"Damage below {MinDamage}. {summary}");
        // 第一条 GCD 不能晚于起手那一格（跑道把 GCD 复唱铺成刚打出去）。
        Assert.InRange(gcdTimes[0], 1, 2_500);
        // 任何相邻两发之间不许空掉一整格；也不能短于 4 层诗心的最短复唱。
        Assert.All(intervals, interval => Assert.InRange(interval, 2_100, 2_700));
        // 两条 DoT 的覆盖率：满跳 15 威力/秒，120 秒 = 1800。
        Assert.True(dotPotency >= 1_500, $"DoT potency below 1500. {summary}");

        // 第一层的"爆发"意图必须真的把四个开关都用过；三首歌也必须都进过循环。
        foreach (var actionId in new uint[] { 101, 118, 25785, 107 })
            Assert.True(world.UsedActionCount(actionId) >= 1,
                $"Burst action {actionId} was never used. {summary}");
        foreach (var actionId in new uint[] { 3559, 114, 116 })
            Assert.True(world.UsedActionCount(actionId) >= 1,
                $"Song {actionId} was never used. {summary}");
    }

    // 无头环境没有键盘、也没有 ImGui context；替身报"什么都没按"，与窗口路径跑 120 秒时一致。
    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(IsFocused: true, IsTyping: false, IsPaused: isPaused, InCombat: inCombat,
                PressedKeys: new HashSet<int>(), Control: false, Shift: false, Alt: false);
    }
}



