using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 倒计时跑道上的端到端行为：**决策由规划器算出来，不由写死的动作 id**。
///
/// <para>
/// 这些用例跑的是真实世界 + 真实调度器 + 真实策略，不是内核单点。判据是三条：
/// </para>
/// <list type="number">
/// <item><description>倒计时里**会出手**（预拉确实发生了，否则这套判据只是"什么都不许做"）；</description></item>
/// <item><description>会命中目标的动作，**落地时刻不早于开怪前 300 ms**；</description></item>
/// <item><description>抢开之后（<c>InCombat</c> 翻真、倒计时读数可能残留）**照常出手**，不被预拉门卡住。</description></item>
/// </list>
/// </summary>
public sealed class BardCountdownEpisodeTests
{
    // 判据常量必须与 `BardPlanningKernel` 的两个常量同步。它们是**故意的重复**：
    // 这里若直接读内核私有常量，就测不到"改了常量却没同步读数"。
    private const long LandingGuardMs = 300;
    private const long LandingDelayMs = 1_200;

    [Fact]
    public void TheCountdownRunPrePullsAndNothingLandsBeforeTheGuardLine()
    {
        const long countdownMs = 12_000;
        var result = Run(countdownMs, durationMs: 20_000);

        // ① 预拉真的发生了：倒计时里就有动作落地。
        var duringCountdown = result.Trace.Where(entry => entry.AtMs < countdownMs).ToList();
        Assert.True(
            duringCountdown.Count > 0,
            $"nothing was submitted during the countdown; trace={Describe(result)}");

        // ② 会命中目标的动作，落地时刻不早于开怪前 300 ms。
        //
        // 这里复算"落地 = 按下 + 1 200"：这条算式是内核判据的**同一份**，
        // 复算一遍才能发现"判据放行了、实际提交却更早"这种两处口径分叉。
        var pullAtMs = countdownMs;
        var earliestAllowedMs = pullAtMs - LandingGuardMs;
        foreach (var entry in result.Trace)
        {
            if (!HitsTarget(entry.ActionId))
                continue;
            var landingMs = entry.AtMs + LandingDelayMs;
            Assert.True(
                landingMs >= earliestAllowedMs,
                $"action {entry.ActionId} was pressed at {entry.AtMs} ms and lands at {landingMs} ms, "
                + $"which is before the pre-pull line of {earliestAllowedMs} ms; trace={Describe(result)}");
        }
    }

    [Fact]
    public void TheFirstHitIsHeldBackToTheLineInsteadOfBeingPressedAtTheStart()
    {
        const long countdownMs = 12_000;
        var result = Run(countdownMs, durationMs: 20_000);

        var firstHit = result.Trace.FirstOrDefault(entry => HitsTarget(entry.ActionId));
        Assert.True(firstHit.ActionId != 0, $"no hostile action was ever submitted; trace={Describe(result)}");

        // 倒计时一开始（第一帧 100 ms）就按下去的话，落地会在 1 300 ms，
        // 比"开怪前 300 ms"早了整整 10 700 ms —— 那正是这条判据要挡的形状。
        Assert.True(
            firstHit.AtMs > 1_000,
            $"the first hostile action was pressed at {firstHit.AtMs} ms, which is the very start of the countdown");

        // 而且它必须**接近**那条线：不是"干脆不出手"。
        var earliestAllowedMs = countdownMs - LandingGuardMs - LandingDelayMs;
        Assert.True(
            firstHit.AtMs >= earliestAllowedMs,
            $"the first hostile action was pressed at {firstHit.AtMs} ms, earlier than {earliestAllowedMs} ms");
        Assert.True(
            firstHit.AtMs <= countdownMs,
            $"the first hostile action was pressed at {firstHit.AtMs} ms, after the pull at {countdownMs} ms");
    }

    [Fact]
    public void AFightThatStartsEarlyKeepsRunningInsteadOfFreezingOnThePrePullGate()
    {
        // 抢开：队友在倒计时还剩 4 秒时把 Boss 拉起来。世界的形态是
        // `InCombat = true` 而 `CountdownRemainingMs` 还残留着读数——
        // 投影必须让 `InCombat` 优先，否则预拉门会继续按"还没开怪"判，
        // 于是头几秒一发都不出（而这正是"ACR 乱了"的形状）。
        var world = TrainingWorld.Create();
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter with
        {
            InCombat = true,
            CountdownRemainingMs = 4_000,
        });

        var policy = BardPolicy.Create(BardTuning.Prior);
        var host = new PolicyRotationHost(policy);
        var pump = new WorldFramePump(world, host);
        pump.Run(6_000, 100, 2);

        Assert.True(
            world.ActionRequests > 0,
            $"the rotation submitted nothing for 6 s after an early pull; requests={world.ActionRequests}");
    }

    // "会命中目标"的判据**不能**用 `BardActions.Of(action).Potency`——`BardActionDef` 是包的
    // 决策面条目，没有威力字段（威力在事实表与 `BardPotencyScalings` 里）。
    // 这里用事实表的"是否有目标侧施加状态"+"是否纯伤害"两条合一：
    // 诗人所有会伤害 Boss 的动作要么有威力，要么给目标挂 DoT。
    private static bool HitsTarget(uint actionId)
    {
        var spec = BardActionTable.Find((int)actionId);
        if (spec is null)
            return false;
        return BardActionTable.RequiresHostileTarget(spec) || spec.Potency > 0f;
    }

    private static string Describe(EpisodeResult result)
        => string.Join(", ", result.Trace.Take(20).Select(entry => $"{entry.AtMs}:{entry.ActionId}"));

    private static EpisodeResult Run(long countdownMs, int durationMs)
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
        var runner = new BardEpisodeRunner(policy, openerPlanKey: null);
        var options = new EpisodeOptions(DurationMs: durationMs, CountdownMs: countdownMs);
        var scenario = new EpisodeScenario("countdown-episode", DurationMs: durationMs);
        return runner.Run(options, scenario);
    }
}

