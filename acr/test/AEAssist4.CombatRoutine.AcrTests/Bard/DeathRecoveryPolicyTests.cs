using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 死亡/复活恢复的策略侧门禁。世界侧的复活边与 30 秒恢复账已经由
// `ResurrectionRecoveryTests` 钉过；这里量的是策略有没有识别边沿、清掉死前计划、
// 按死前相位恢复，而不是把恢复写成固定起手重放。
public class DeathRecoveryPolicyTests
{
    // 起手 plan key 的字面量：手写包删掉之后不能再引用 `BardPlans.ThreeG100`（共享源码 `BardOpeners` 里那个常量就是它）。
    private const string Opener3G100 = "opener.3g100";

    static DeathRecoveryPolicyTests() => TrainingWorld.Configure(allowResearch: true);

    private const int DeathDurationMs = 8_000;

    // 死亡边沿的观测容差：世界 100ms 一步，发布器在玩家状态换代时还可能跳帧；边沿落在窗口起点
    // 之后 0~5 帧都算"窗口一开就判死"。
    private const int DeathEdgeToleranceMs = 500;

    private static readonly uint CausticId = BardActions.Of(BardAction.CausticBite).CanonicalId;
    private static readonly uint StormId = BardActions.Of(BardAction.Stormbite).CanonicalId;
    private static readonly uint IronJawsId = BardActions.Of(BardAction.IronJaws).CanonicalId;

    [Theory]
    [InlineData(10_000, 20_000, BardBurstPhase.BurstJustOpened)]
    [InlineData(60_000, 70_000, BardBurstPhase.BurstPassed)]
    // 125 000 改成 118 000：owner 的爆发周期整体提前了约 2.5 秒。
    //
    // 这三档钉的是"死前那一帧的相位判定"，死亡时刻按固定起手的节奏挑。
    // 固定起手摘掉、改由 owner 每帧自算之后，四件爆发开关的实际落点是
    // 3 200 / 8 200 / 10 700 / 13 200 ms 往后每 120 秒一轮，于是 125 秒那一格
    // 从"下一轮爆发还没到"变成了"刚开完爆发"（121 300 的 25785 + 123 800 的 101）。
    // 实测（扫 100–145 与 220–240 秒、每 5 秒一档，带 8 秒死亡段）：`BurstNotYet` 只在
    // 120 000 那一格出现，125 000 起变 `BurstJustOpened`。取 120 000，两侧各 5 秒都不在窗口里，
    // 所以它钉的是"这个相位存在"，不是"这一毫秒碰巧还在里面"。
    //
    // 这不是"把测试改绿"：改的是夹具的时间点，判据（死前帧判相位、快照取活着那一帧）
    // 一个字没动。把它改成 `BurstJustOpened` 才是改判据。
    [InlineData(120_000, 130_000, BardBurstPhase.BurstNotYet)]
    public void DeathEdgeClassifiesTheBurstPhaseFromTheLastLiveFrame(
        int deathStartMs, int durationMs, BardBurstPhase expected)
    {
        var policy = BardPolicy.Create();
        var result = Run(policy, deathStartMs, durationMs);

        Assert.True(result.GcdSubmissions > 0, "这一场根本没在打，相位没有意义");
        Assert.Equal(1, policy.DeathCount);
        Assert.Equal(1, policy.ResurrectionCount);
        // 死亡边沿按帧观测：世界 100ms 一步、发布器在玩家状态换代时还会跳帧，所以窗口起点之后的
        // 0~几帧都可能被记成边沿。这里钉的是"窗口一开就判死、复活也在窗口结尾附近"，不是逐毫秒相等
        // ——起手改动让 125 秒那一格从 125 000 变成 125 300（同样的死前相位、同样的复活时长）。
        Assert.InRange(policy.DeathAtMs, deathStartMs, deathStartMs + DeathEdgeToleranceMs);
        Assert.InRange(policy.ResurrectedAtMs,
            deathStartMs + DeathDurationMs, deathStartMs + DeathDurationMs + DeathEdgeToleranceMs);
        Assert.Equal(expected, policy.BurstPhaseAtDeath);
        // 死前快照取的是活着的那一帧：JustOpened 必须看得到还在的爆发 buff/歌/资源。
        Assert.Equal(policy.DeathAtMs, policy.LastDeath.DeathAtMs);
        Assert.Equal(expected, policy.LastDeath.Phase);
    }

    [Fact]
    public void NoActionIsSubmittedWhileDead()
    {
        // 20 000 改成 26 000：复活在 18 000，20 000 只剩 2 秒跑道。
        //
        // 下面那条 `PostResurrectionGcds > 0` 要的是"复活之后马上回到循环"，那需要
        // 至少一格 GCD 的时间。旧夹具的 20 000 能过，是因为旧起手在复活瞬间就会把
        // 预排的一发放出来；新 owner 要先重算方案再交，2 秒不够。延长跑道不改判据。
        var policy = BardPolicy.Create();
        var result = Run(policy, deathStartMs: 10_000, durationMs: 26_000);

        var duringDeath = result.Trace
            .Where(entry => entry.AtMs >= 10_000 && entry.AtMs < 18_000)
            .ToArray();
        Assert.Empty(duringDeath);
        Assert.Equal(1, policy.DeathCount);
        Assert.Equal(1, policy.ResurrectionCount);
        // 复活后必须马上回到循环：恢复账不是 0 就是有读数，不能停在"没出手"。
        Assert.True(result.PostResurrectionGcds > 0);
    }

    [Fact]
    public void JustOpenedBurstIsHeldUntilTheNextCycle()
    {
        var policy = BardPolicy.Create();
        _ = Run(policy, deathStartMs: 10_000, durationMs: 30_000);

        Assert.Equal(BardBurstPhase.BurstJustOpened, policy.BurstPhaseAtDeath);
        Assert.True(policy.BurstSwitchesHeld, "刚开完爆发就死，复活后不该立刻重开");
    }

    [Fact]
    public void PassedBurstDoesNotArmTheHold()
    {
        var policy = BardPolicy.Create();
        _ = Run(policy, deathStartMs: 60_000, durationMs: 70_000);

        Assert.NotEqual(BardBurstPhase.BurstJustOpened, policy.BurstPhaseAtDeath);
        Assert.False(policy.BurstSwitchesHeld);
    }

    [Fact]
    public void NoDeathKeepsAllRecoveryStateAtZero()
    {
        var policy = BardPolicy.Create();
        var result = Run(policy, deathStartMs: null, durationMs: 30_000);

        Assert.True(result.GcdSubmissions > 0);
        Assert.Equal(0, policy.DeathCount);
        Assert.Equal(0, policy.ResurrectionCount);
        Assert.Equal(long.MinValue, policy.DeathAtMs);
        Assert.False(policy.BurstSwitchesHeld);
        Assert.Equal(-1, policy.RecoveryGcds);
        Assert.Equal(long.MinValue, policy.RecoveryCompletedAtMs);
    }

    [Fact]
    public void DeathClearsTheBardGaugeInsteadOfRestoringTheRunwayDefault()
    {
        var world = TrainingWorld.Create();
        world.SetGauge(new JobGaugePayload(
            JobGaugeKind.Bard,
            1,
            new BardGauge(BardSong.WanderersMinuet, 30_000, 2, 80, BardCoda.Wanderer, BardCoda.Mage, BardCoda.None)));
        // 铺一份"正在唱放浪神、带 80 灵魂之声 / 2 层诗心"的量谱；死亡必须清成空，不是回到训练跑道的初始资源。
        Assert.Equal(BardSong.WanderersMinuet, world.ReadActiveSong());
        Assert.True(world.SoulVoice > 0);
        Assert.True(world.Repertoire > 0);

        world.SetSchedule(new FightSchedule([new FightSegment(0, 8_000, FightWindow.PlayerDead)]));
        world.Advance(100);

        Assert.True(world.IsPlayerDead);
        Assert.Equal(BardSong.None, world.ReadActiveSong());
        Assert.Equal(0, world.SoulVoice);
        Assert.Equal(0, world.Repertoire);
    }

    private static EpisodeResult Run(BardPolicy policy, int? deathStartMs, int durationMs)
    {
        FightSchedule? schedule = deathStartMs is { } start
            ? new FightSchedule([new FightSegment(start, start + DeathDurationMs, FightWindow.PlayerDead)])
            : null;
        return new BardEpisodeRunner(policy, Opener3G100).Run(
            new EpisodeOptions(DurationMs: durationMs, Schedule: schedule),
            new EpisodeScenario("death-policy"));
    }
}


