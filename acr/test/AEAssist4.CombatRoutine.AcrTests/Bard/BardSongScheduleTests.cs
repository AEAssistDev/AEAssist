using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 三首歌是一圈 120 秒的三元周期：每首唱 45 秒，切歌点由排班表给出，
/// 于是每一段都必须落在"一首歌的合理长度"里，且三首都得唱到。
///
/// <para>
/// 这一条钉的是机制性质，不是某个实现：歌 45 秒、复唱 120 秒，三首一共 135 秒，
/// 所以任何一段短于 33 秒都意味着"这首歌没唱满就被掐掉"，长于 46.5 秒则意味着
/// 歌已经到期（45 秒 + 1.5 秒的余量）还没换。两种偏差都会让后面的歌被挤掉，
/// 最终在读数上表现为"循环看着还在转，实际上有三分之一的战斗没有歌"。
/// </para>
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
