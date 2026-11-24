using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 三首歌是一圈 120 秒的三元周期：每首唱 45 秒、复唱 120 秒，切歌点由排班表给出。
/// 每段必须落在 33–46.5 秒：短于 33 秒说明歌没唱满就被掐掉，长于 46.5 秒说明到期还没换。
/// </summary>
public sealed class BardSongScheduleTests
{
    private const uint WanderersMinuet = 3_559;
    private const uint MagesBallad = 114;
    private const uint ArmysPaeon = 116;

    private const long ShortestSegmentMs = 33_000;
    private const long LongestSegmentMs = 46_500;

    static BardSongScheduleTests() => TrainingWorld.Configure(allowResearch: true);

    [Fact]
    public void EverySegmentSingsItsShareAndNoSongGoesMissing()
    {
        var result = Run(BardPolicy.Create());

        AssertSongCycle(result);
    }

    private static EpisodeResult Run(BardPolicy policy)
    {
        var runner = new BardEpisodeRunner(policy, "opener.3g100");
        return runner.Run(
            new EpisodeOptions(DurationMs: 150_000),
            new EpisodeScenario("song-cycle-150s", DurationMs: 150_000));
    }

    private static void AssertSongCycle(EpisodeResult result)
    {
        var casts = new List<(long AtMs, uint ActionId)>();
        foreach (var entry in result.Trace)
        {
            if (entry.ActionId is MagesBallad or ArmysPaeon or WanderersMinuet)
                casts.Add((entry.AtMs, entry.ActionId));
        }

        Assert.True(
            casts.Count >= 3,
            $"the cycle must turn at least once in 150s; trace has {result.Trace.Count} steps and {casts.Count} songs");

        var sung = new HashSet<uint>(casts.Select(cast => cast.ActionId));
        Assert.True(
            sung.Count == 3,
            $"all three songs must be sung; got {string.Join(",", sung)}");

        for (var index = 1; index < casts.Count; index++)
        {
            var segment = casts[index].AtMs - casts[index - 1].AtMs;
            Assert.InRange(segment, ShortestSegmentMs, LongestSegmentMs);
        }
    }
}
