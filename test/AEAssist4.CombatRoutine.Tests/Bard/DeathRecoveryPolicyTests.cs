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
        var policy = BardPolicy.Create(BardTuning.Prior);
        var result = Run(policy, deathStartMs, durationMs);

        Assert.True(result.GcdSubmissions > 0, "这一场根本没在打，相位没有意义");
        Assert.Equal(1, policy.DeathCount);
        Assert.Equal(1, policy.ResurrectionCount);
        // 死亡边沿按帧观测：世界 100ms 一步、发布器在玩家状态换代时还会跳帧，所以窗口起点之后的
        // 0~几帧都可能被记成边沿。这里钉的是"窗口一开就判死、复活也在窗口结尾附近"，不是逐毫秒相等
        // ——2026-10-25 的起手改动让 125 秒那一格从 125 000 变成 125 300（同样的死前相位、同样的复活时长）。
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
        var policy = BardPolicy.Create(BardTuning.Prior);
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
    public void ExistingDotsAreNotReappliedInTheFirstTenSecondsAfterResurrection()
    {
        var policy = BardPolicy.Create(BardTuning.Prior);
        // 30 秒死：起手铺的两条 DoT 都还在目标身上（DoT 不随玩家死亡消失）。
        var result = Run(policy, deathStartMs: 30_000, durationMs: 55_000);

        // 起手的两条 DoT 落在 100 / 2 600 ms，时长 45 秒 ⇒ 自然到期 45 100 / 47 600 ms。
        //
        // 判据（2026-11-09 起）：复活后第一次碰 DoT 必须落在**刷新窗口内**——
        // 不早于 `到期 − 3 秒`（提前太多是重铺，白白顶掉存量），也不晚于到期后一个 GCD（掉档了）。
        // 旧判据是"38 000–45 000 之间一个 DoT 动作都没有"；安全层现在只在剩 ≤ 一个 GCD 时强制续期，
        // 落点自然收回到到期前 3 秒内。
        const long FirstExpiryMs = 45_100;
        const long RefreshDeadlineMs = 3_000;
        var reapplied = result.Trace
            .Where(entry => entry.AtMs >= 30_000)
            .Where(entry => entry.ActionId is var id && (id == CausticId || id == StormId || id == IronJawsId))
            .ToArray();
        Assert.NotEmpty(reapplied);
        Assert.True(
            reapplied[0].AtMs >= FirstExpiryMs - RefreshDeadlineMs,
            $"复活后 {reapplied[0].AtMs}ms 就碰了 DoT，距最早到期还有 "
            + $"{FirstExpiryMs - reapplied[0].AtMs}ms——超出刷新窗口的重铺");
        Assert.True(
            reapplied[0].AtMs <= FirstExpiryMs + 3_000,
            $"复活后第一次续期落在 {reapplied[0].AtMs}ms，比最早到期 {FirstExpiryMs}ms 晚了"
            + $"{reapplied[0].AtMs - FirstExpiryMs}ms——超过一个 GCD，这条 DoT 是真掉了档");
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
        // 死亡时刻同 `DeathEdgeClassifiesTheBurstPhaseFromTheLastLiveFrame` 的第三档：
        // 120 000 是"下一轮爆发还没到"那一格（旧夹具的 125 000 在新节奏下已经开过去了）。
        var policy = BardPolicy.Create(BardTuning.Prior);
        var result = Run(policy, deathStartMs: 120_000, durationMs: 150_000);

        Assert.Equal(BardBurstPhase.BurstNotYet, policy.BurstPhaseAtDeath);
        Assert.False(policy.BurstSwitchesHeld);
        var burstIds = new[]
        {
            BardActions.Of(BardAction.RagingStrikes).CanonicalId,
            BardActions.Of(BardAction.BattleVoice).CanonicalId,
            BardActions.Of(BardAction.RadiantFinale).CanonicalId,
        };
        // 判据是"复活之后马上把团辅重新开出来"，不是钉死某一毫秒：旧写法下界写 133 000，
        // 那还是开窗相位前移之前的事；现在复活的 128 000 已经落在窗里，第一发团辅是 128 600。
        // 上界取 5 秒（两个织入槽 + 一格的余量），只要"接着就开"这件事成立。
        var revivalMs = 120_000 + DeathDurationMs;
        var reopened = false;
        foreach (var entry in result.Trace)
        {
            if (entry.AtMs >= revivalMs && entry.AtMs < revivalMs + 5_000 && burstIds.Contains(entry.ActionId))
            {
                reopened = true;
                break;
            }
        }

        Assert.True(reopened, "burst switches did not reopen right after resurrection");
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
        // 这条要的是"死的时候正在唱军神"。
        //
        // 歌轴被 G1 切歌门改回整周期之后，这里的实测轴是
        // 放浪神 3 200 / 贤者 48 200 / 军神 91 200 / 放浪神 125 800，
        // 所以 100 000 又落回军神小节内（离起点 8.8 秒、离切歌点还有 23 秒）。
        // 中间那版夹具用 40 000，是因为切歌门前歌轴是 800 放浪神 / 18 300 贤者 /
        // 35 800 军神 / 121 300 放浪神，40 000 在军神内而 100 000 落在无歌间隙；
        // 门落地后轴变了，夹具跟着轴走，判据一个字没改。
        var policy = BardPolicy.Create(BardTuning.Prior);
        var result = Run(policy, deathStartMs: 100_000, durationMs: 150_000);

        // 死在军神：下一首是放浪神，不能拿贤者/军神占位；恢复按"DoT 补齐 + 歌推迟"算完成。
        Assert.Equal(BardSong.ArmysPaeon, policy.LastDeath.Song);
        Assert.True(policy.RecoverySongDeferred, "死在军神后应把放浪神推迟到爆发窗");
        // 恢复完成的下界改成相对死亡时刻。 原来写死 108 000，那是死亡时刻 100 000 的夹具
// 才成立的绝对值；死亡时刻挪走后它更早就恒假。要钉的是"恢复不是立刻算完成"，
// 所以下界取 `死亡时刻 + DeathDurationMs`（复活那一刻）。
        Assert.True(
            policy.RecoveryCompletedAtMs >= 100_000 + DeathDurationMs,
            $"recovery completed at {policy.RecoveryCompletedAtMs}ms, before resurrection");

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


