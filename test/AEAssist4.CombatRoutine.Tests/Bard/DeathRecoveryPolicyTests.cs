using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// P2.5：死亡/复活恢复的**策略侧**门禁。世界侧的复活边与 30 秒恢复账已经由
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
    [InlineData(125_000, 135_000, BardBurstPhase.BurstNotYet)]
    public void DeathEdgeClassifiesTheBurstPhaseFromTheLastLiveFrame(
        int deathStartMs, int durationMs, BardBurstPhase expected)
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
        var result = Run(policy, deathStartMs, durationMs);

        Assert.True(result.GcdSubmissions > 0, "这一场根本没在打，相位没有意义");
        Assert.Equal(1, policy.DeathCount);
        Assert.Equal(1, policy.ResurrectionCount);
        // 死亡边沿按**帧**观测：世界 100ms 一步、发布器在玩家状态换代时还会跳帧，所以窗口起点之后的
        // 0~几帧都可能被记成边沿。这里钉的是"窗口一开就判死、复活也在窗口结尾附近"，不是逐毫秒相等
        // ——2026-10-25 的起手改动让 125 秒那一格从 125 000 变成 125 300（同样的死前相位、同样的复活时长）。
        Assert.InRange(policy.DeathAtMs, deathStartMs, deathStartMs + DeathEdgeToleranceMs);
        Assert.InRange(policy.ResurrectedAtMs,
            deathStartMs + DeathDurationMs, deathStartMs + DeathDurationMs + DeathEdgeToleranceMs);
        Assert.Equal(expected, policy.BurstPhaseAtDeath);
        // 死前快照取的是**活着**的那一帧：JustOpened 必须看得到还在的爆发 buff/歌/资源。
        Assert.Equal(policy.DeathAtMs, policy.LastDeath.DeathAtMs);
        Assert.Equal(expected, policy.LastDeath.Phase);
    }

    [Fact]
    public void NoActionIsSubmittedWhileDead()
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
        var result = Run(policy, deathStartMs: 10_000, durationMs: 20_000);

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
    public void ExistingDotsAreNotReappliedInTheFirstTenSecondsAfterResurrection()
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
        // 30 秒死：起手铺的两条 DoT 都还在目标身上（DoT 不随玩家死亡消失）。
        var result = Run(policy, deathStartMs: 30_000, durationMs: 55_000);

        var reapplied = result.Trace
            .Where(entry => entry.AtMs >= 38_000 && entry.AtMs < 48_000)
            .Where(entry => entry.ActionId is var id && (id == CausticId || id == StormId || id == IronJawsId))
            .ToArray();
        Assert.Empty(reapplied);
        Assert.True(policy.RecoveryCompletedAtMs >= 38_000, "复活后 30 秒内没有恢复完成");
        Assert.InRange(policy.RecoveryGcds, 0, 6);
    }

    [Fact]
    public void JustOpenedBurstIsHeldUntilTheNextCycle()
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
        _ = Run(policy, deathStartMs: 10_000, durationMs: 30_000);

        Assert.Equal(BardBurstPhase.BurstJustOpened, policy.BurstPhaseAtDeath);
        Assert.True(policy.BurstSwitchesHeld, "刚开完爆发就死，复活后不该立刻重开");
    }

    [Fact]
    public void PassedBurstDoesNotArmTheHold()
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
        _ = Run(policy, deathStartMs: 60_000, durationMs: 70_000);

        Assert.NotEqual(BardBurstPhase.BurstJustOpened, policy.BurstPhaseAtDeath);
        Assert.False(policy.BurstSwitchesHeld);
    }

    [Fact]
    public void NotYetBurstReopensInTheWindowThatIsStillAhead()
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
        var result = Run(policy, deathStartMs: 125_000, durationMs: 150_000);

        Assert.Equal(BardBurstPhase.BurstNotYet, policy.BurstPhaseAtDeath);
        Assert.False(policy.BurstSwitchesHeld);
        var burstIds = new[]
        {
            BardActions.Of(BardAction.RagingStrikes).CanonicalId,
            BardActions.Of(BardAction.BattleVoice).CanonicalId,
            BardActions.Of(BardAction.RadiantFinale).CanonicalId,
        };
        Assert.Contains(
            result.Trace,
            entry => entry.AtMs >= 133_000 && entry.AtMs < 150_000 && burstIds.Contains(entry.ActionId));
    }

    [Fact]
    public void NoDeathKeepsAllRecoveryStateAtZero()
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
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
        Assert.Equal(BardSong.WanderersMinuet, world.ActiveSong);
        Assert.True(world.SoulVoice > 0);
        Assert.True(world.Repertoire > 0);

        world.SetSchedule(new FightSchedule([new FightSegment(0, 8_000, FightWindow.PlayerDead)]));
        world.Advance(100);

        Assert.True(world.IsPlayerDead);
        Assert.Equal(BardSong.None, world.ActiveSong);
        Assert.Equal(0, world.SoulVoice);
        Assert.Equal(0, world.Repertoire);
    }

    [Fact]
    public void DeathDuringArmysDefersWanderersUntilTheBurstWindow()
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
        var result = Run(policy, deathStartMs: 100_000, durationMs: 150_000);

        // 死在军神：下一首是放浪神，不能拿贤者/军神占位；恢复按"DoT 补齐 + 歌推迟"算完成。
        Assert.Equal(BardSong.ArmysPaeon, policy.LastDeath.Song);
        Assert.True(policy.RecoverySongDeferred, "死在军神后应把放浪神推迟到爆发窗");
        Assert.True(policy.RecoveryCompletedAtMs >= 108_000);

        var wanderersId = BardActions.Of(BardAction.WanderersMinuet).CanonicalId;
        Assert.Contains(
            result.Trace,
            entry => entry.AtMs >= 120_000 && entry.AtMs < 145_000 && entry.ActionId == wanderersId);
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
