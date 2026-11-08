using System;
using System.Collections.Generic;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 歌轴是固定周期：放浪神 43 秒、贤者 43 秒、军神 34 秒（`BardSongCycle`）。
///
/// <para>
/// 真机 2026-11-08 的 199 秒木桩里，军神唱到了 46 秒、整条周期后移——原因是"到点要不要唱"
/// 交给了近零边距的 L2 Song 位。现在切歌门判"到点且是周期下一首"时直接升成 Fire，
/// 这两条测试把切点钉住：
/// 一条走正常策略，一条把整个 L2 关掉（`DirectiveNet.Zero`，相当于"Song 位永远是 0"）。
/// </para>
/// </summary>
public class BardSongScheduleTests
{
    private const uint WanderersMinuet = 3_559;
    private const uint MagesBallad = 114;
    private const uint ArmysPaeon = 116;

    static BardSongScheduleTests() => TrainingWorld.Configure(allowResearch: true);

    [Fact]
    public void TheSongCycleKeepsItsFixedCutTimes()
    {
        var result = Run(BardPolicy.Create(BardTuning.Prior));

        AssertCutTimes(result);

        // 军神只唱 34 秒（比另两首短 9 秒）：这条是周期形状，不是抖动。
        var paeonLength = Times(result, WanderersMinuet)[1] - Times(result, ArmysPaeon)[0];
        Assert.True(paeonLength is >= 31_000 and <= 37_000, $"armys-paeon length={paeonLength}ms");
    }

    /// <summary>
    /// 即使 L2 一个位都不亮，歌轴也必须按周期转（到点即唱的强制 Fire 保留）。
    ///
    /// <para>
    /// 这正是真机故障的形状：`Song` 位是近零边距的抛硬币，真机上一直是 0，于是"到点该切"被
    /// `Judge` 判成 Skip，军神一路唱到自然到期。切歌门只回答"还没到点"，回答不了"到点要唱"。
    /// </para>
    /// </summary>
    [Fact]
    public void TheCycleStillTurnsWithEveryDirectiveBitOff()
    {
        var result = Run(BardPolicy.Create(new BardPolicyOptions { Net = DirectiveNet.Zero }));

        AssertCutTimes(result);
    }

    private static void AssertCutTimes(EpisodeResult result)
    {
        var wanderers = Times(result, WanderersMinuet);
        var ballad = Times(result, MagesBallad);
        var paeon = Times(result, ArmysPaeon);

        Assert.True(wanderers.Count >= 2, $"wanderers-minuet: {wanderers.Count} casts");
        Assert.True(ballad.Count >= 1, $"mages-ballad: {ballad.Count} casts");
        Assert.True(paeon.Count >= 1, $"armys-paeon: {paeon.Count} casts");

        // 切点是"上一首唱满 43 秒"：允许一个 GCD 的排布余量，但不容许拖到 46 秒。
        Assert.InRange(ballad[0], 40_000, 46_000);
        Assert.InRange(paeon[0], 83_000, 89_000);
        Assert.InRange(wanderers[1], 116_000, 123_000);
    }

    private static EpisodeResult Run(BardPolicy policy)
    {
        var runner = new BardEpisodeRunner(policy, "opener.3g100");
        return runner.Run(
            new EpisodeOptions(DurationMs: 150_000),
            new EpisodeScenario("song-cycle-150s", DurationMs: 150_000));
    }

    private static List<long> Times(EpisodeResult result, uint actionId)
    {
        var times = new List<long>();
        foreach (var entry in result.Trace)
        {
            if (entry.ActionId == actionId)
                times.Add(entry.AtMs);
        }

        return times;
    }
}
