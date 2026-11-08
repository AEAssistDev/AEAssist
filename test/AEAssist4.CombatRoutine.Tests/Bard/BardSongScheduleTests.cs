using System;
using System.Collections.Generic;
using System.Linq;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 歌轴**不再有固定切点**（§7 Step 3）：切哪一首由三个 Fire 位与 `BardSongValue.Delta` 决定，
/// 切歌门只保留"别把还在跳的歌扔掉"这一条时间规则（`BardSongCutGate`）。
///
/// <para>
/// 所以这里钉的是**性质**，不是三个绝对时刻：每一段歌都唱够了它该唱的余量、相邻两段之间没有
/// 空窗、150 秒里三首都唱到过。原来那三条 `InRange(40_000…46_000)` 钉的是"贤者先唱"，而
/// 那个顺序现在是学出来的——钉死它会挡住所有重训。
/// </para>
/// <para>
/// 两条测试走同一组性质：一条用入包模型，一条把整个 L2 关掉（`DirectiveNet.Zero`）。后者是
/// 真机故障的形状（位常灭），它证明歌轴现在由 L1 的歌价值驱动，而不是靠位或"到点即唱"。
/// </para>
/// </summary>
public class BardSongScheduleTests
{
    private const uint WanderersMinuet = 3_559;
    private const uint MagesBallad = 114;
    private const uint ArmysPaeon = 116;

    // 一段歌的允许长度：军神按布局只唱 34 秒（`CutLeadMs` 11 秒），其余两首 43 秒；
    // 上界 = 45 秒（唱满）+ 一个 GCD 的排布余量。
    private const long ShortestSegmentMs = 33_000;
    private const long LongestSegmentMs = 46_500;

    static BardSongScheduleTests() => TrainingWorld.Configure(allowResearch: true);

    [Fact]
    public void EverySegmentSingsItsShareAndNoSongGoesMissing()
    {
        var result = Run(BardPolicy.Create(BardTuning.Prior));
        AssertSongCycle(result);
    }

    /// <summary>
    /// 即使 L2 一个位都不亮，歌轴也必须自己转起来：`SongValue.Delta` 让换歌是一发正收益的能力技。
    ///
    /// <para>
    /// 这正是真机故障的形状：位是近零边距的抛硬币，真机上一直是 0，于是"到点该切"被
    /// `Judge` 判成 Skip、军神一路唱到自然到期。§7 Step 3 删掉"到点即唱升 Fire"之后，
    /// 这条测试守的是"删掉之后歌还在转"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheCycleStillTurnsWithEveryDirectiveBitOff()
    {
        var result = Run(BardPolicy.Create(new BardPolicyOptions { Net = DirectiveNet.Zero }));
        AssertSongCycle(result);
    }

    private static void AssertSongCycle(EpisodeResult result)
    {
        var casts = new List<(long AtMs, uint Id)>();
        foreach (var entry in result.Trace)
        {
            if (entry.ActionId is MagesBallad or ArmysPaeon or WanderersMinuet)
                casts.Add((entry.AtMs, entry.ActionId));
        }

        Assert.True(casts.Count >= 3, $"song casts: {casts.Count}");

        // 三首都得唱到：任何一首缺席都说明"切哪首"退化成了单一首歌。
        var sung = casts.Select(cast => cast.Id).Distinct().ToArray();
        Assert.Equal(3, sung.Length);

        // 相邻两段：既不能提前扔掉（< 33 秒 = 把还在跳的歌烧了），也不能有空窗（> 46.5 秒）。
        for (var index = 1; index < casts.Count; index++)
        {
            var segment = casts[index].AtMs - casts[index - 1].AtMs;
            Assert.InRange(segment, ShortestSegmentMs, LongestSegmentMs);
        }
    }

    private static EpisodeResult Run(BardPolicy policy)
    {
        var runner = new BardEpisodeRunner(policy, "opener.3g100");
        return runner.Run(
            new EpisodeOptions(DurationMs: 150_000),
            new EpisodeScenario("song-cycle-150s", DurationMs: 150_000));
    }
}
