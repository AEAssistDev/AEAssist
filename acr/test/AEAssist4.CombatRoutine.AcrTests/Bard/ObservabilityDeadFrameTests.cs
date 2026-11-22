using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `songLapse` 只该计"活着却没歌"的毫秒：死亡期间世界清掉自身状态、歌也交不出去，
// 那一段不是策略失误。这里直接驱动观测层，把同一段断档拆成两半：
// * 死亡窗盖住断档的后半 ⇒ 只记前半（活着的那段）；
// * 死亡窗盖住整段 ⇒ 一秒都不记，但切点仍然要出读数。
//
// 世界时钟与观测的 `atMs` 必须同步推进：观测读的是 `world.IsPlayerDead`，
// 时钟差 1 秒就会把死亡窗记到错误的帧上（这是本用例第一版踩到的坑）。
public class ObservabilityDeadFrameTests
{
    private const long FirstCastMs = 1_000;
    private const long DeathStartMs = 20_000;
    private const long DeathEndMs = 50_000;

    static ObservabilityDeadFrameTests() => TrainingWorld.Configure(allowResearch: true);

    [Fact]
    public void SongLapseCountsOnlyTheAliveHalfOfTheGap()
    {
        // 第一首 1 000 落地、歌长 45 000 ⇒ 46 000 到期；下一首 65 000 才落地。
        var expiryMs = FirstCastMs + BardSongCycle.SongDurationMs;
        const long NextCastMs = 65_000;
        var probe = new Probe();

        probe.ObserveAt(FirstCastMs, SongId(BardSong.WanderersMinuet));
        probe.ObserveAt(DeathStartMs, null);   // 进死亡窗
        probe.ObserveAt(DeathEndMs, null);     // 出死亡窗
        probe.ObserveAt(NextCastMs, SongId(BardSong.MagesBallad));

        var readings = probe.Readings;
        var rawLapseMs = NextCastMs - expiryMs;
        var deadMs = DeathEndMs - Math.Max(expiryMs, DeathStartMs);

        Assert.True(rawLapseMs > 0, "这一段根本没有断档，用例不成立");
        Assert.True(deadMs > 0, "断档必须部分落在死亡窗里，用例才有区分力");
        Assert.Equal(rawLapseMs - deadMs, readings.SongLapseMs);
        Assert.Equal(1, readings.SongLapseCount);
        // 剩余那段是复活后的真实空档，照实计入，不归零。
        Assert.True(readings.SongLapseMs > 0);
    }

    [Fact]
    public void SongLapseInsideADeathWindowIsNotChargedToTheSongPlan()
    {
        // 到期 46 000 落在死亡窗里，下一首正好在复活那一帧落地：整段断档都唱不了。
        var expiryMs = FirstCastMs + BardSongCycle.SongDurationMs;
        var probe = new Probe();

        probe.ObserveAt(FirstCastMs, SongId(BardSong.WanderersMinuet));
        probe.ObserveAt(DeathStartMs, null);
        probe.ObserveAt(DeathEndMs, SongId(BardSong.MagesBallad));

        var readings = probe.Readings;
        Assert.InRange(expiryMs, DeathStartMs, DeathEndMs);
        Assert.True(readings.SongLapseMs == 0, "死亡窗内的断档不该记成策略失误");
        Assert.Equal(0, readings.SongLapseCount);
        // 切点读数仍在：不记断档不等于丢掉这一刀。
        Assert.Contains(readings.Cuts, cut => cut.AtMs == DeathEndMs);
    }

    private static uint SongId(BardSong song) => BardActions.Of(ActionOf(song)).CanonicalId;

    private static BardAction ActionOf(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => BardAction.WanderersMinuet,
        BardSong.MagesBallad => BardAction.MagesBallad,
        _ => BardAction.ArmysPaeon,
    };

    // 观测层 + 世界时钟：每次观测前把世界推到同一个时刻，读数才对得上帧。
    private sealed class Probe
    {
        private readonly SimulatedCombatWorld _world;
        private readonly EpisodeObservability _observability = new();
        private readonly PlannerState _state = default;
        private long _clockMs;

        internal Probe()
        {
            _world = TrainingWorld.Create();
            _world.SetSchedule(new FightSchedule(
                [new FightSegment(DeathStartMs, DeathEndMs, FightWindow.PlayerDead)]));
        }

        internal ObservabilityReadings Readings =>
            _observability.Build(weaveDenied: 0, noteSkippedSong: 0, noteSkippedBurst: 0);

        internal void ObserveAt(long atMs, uint? submittedActionId)
        {
            if (atMs > _clockMs)
            {
                _world.Advance(atMs - _clockMs);
                _clockMs = atMs;
            }

            _observability.Observe(atMs, _world, in _state, false, submittedActionId);
        }
    }
}
