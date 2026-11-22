using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 刚开完爆发就死：保持点必须锚在**时间轴声明的窗起点**上，不是自 buff 的上升沿。
//
// 真实轴（lindwurm/m2s，t=130 秒）里，爆发窗头被歌网格推迟到 129.1 秒才落地，
// 而声明窗 122.2 秒就开了。拿自 buff 边沿当锚会把"窗已开 15.8 秒"读成"刚开 0.9 秒"，
// `remaining >= elapsed` 于是判成"立刻补交"，战斗之声在复活后 0.6 秒撞 `reopened-burst` 门。
//
// 这里把同一形状搬到合成轴上：声明窗 122 200、死亡 [130 000,138 000)，
// 复活后到下一窗（242 200）之间一个爆发开关都不许交。
public class DeathBurstAnchorTests
{
    private const string Opener3G100 = "opener.3g100";

    private const long DeclaredWindowStartMs = 122_200;
    private const long DeclaredWindowEndMs = 146_700;
    private const long DeathAtMs = 130_000;
    private const long ResurrectionMs = 138_000;
    private const long NextWindowStartMs = DeclaredWindowStartMs + 120_000;

    static DeathBurstAnchorTests() => TrainingWorld.Configure(allowResearch: true);

    [Fact]
    public void DeclaredBurstWindowAnchorsTheHoldInsteadOfTheSelfBuffEdge()
    {
        var policy = BardPolicy.Create();
        _ = Run(policy, durationMs: (int)(ResurrectionMs + 12_000));

        Assert.Equal(1, policy.DeathCount);
        Assert.Equal(1, policy.ResurrectionCount);
        Assert.Equal(BardBurstPhase.BurstJustOpened, policy.BurstPhaseAtDeath);
        Assert.True(policy.BurstSwitchesHeld, "声明窗还开着，复活后不该立刻把爆发开关交出去");
    }

    [Fact]
    public void TheReopenedHeadStaysHeldUntilTheNextDeclaredWindow()
    {
        var policy = BardPolicy.Create();
        var result = Run(policy, durationMs: (int)(NextWindowStartMs + 30_000));

        var reopened = result.Trace
            .Where(entry => entry.AtMs >= ResurrectionMs && entry.AtMs < NextWindowStartMs)
            .Where(entry => IsBurstSwitch(entry.ActionId))
            .ToArray();
        Assert.Empty(reopened);
    }

    private static EpisodeResult Run(BardPolicy policy, int durationMs)
    {
        var timeline = new TimelineSchedule(
            durationMs,
            [new TimelineSegment(DeathAtMs, ResurrectionMs, TimelineWindowFlags.PlayerDead)],
            [],
            [],
            [new TimelineBurstWindow(DeclaredWindowStartMs, DeclaredWindowEndMs, TimelineBurstMode.Allowed)]);
        return new BardEpisodeRunner(policy, Opener3G100).Run(
            new EpisodeOptions(DurationMs: durationMs, Schedule: new FightSchedule(timeline)),
            new EpisodeScenario("death-burst-anchor"));
    }

    private static bool IsBurstSwitch(uint actionId) =>
        actionId == BardActions.Of(BardAction.RagingStrikes).CanonicalId
        || actionId == BardActions.Of(BardAction.BattleVoice).CanonicalId
        || actionId == BardActions.Of(BardAction.RadiantFinale).CanonicalId;
}
