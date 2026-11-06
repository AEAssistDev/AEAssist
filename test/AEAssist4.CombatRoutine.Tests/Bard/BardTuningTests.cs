using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// A8a-3c-2：唯一一份收益类参数集 `BardTuning`（10 维）。三条硬约束：
/// <list type="number">
/// <item>先验逐字段等于改造前散落在各处的硬编码常量，所以接进任何消费者都是零回退。</item>
/// <item>10 维基因组经 `ToWeights` / `FromWeights` 往返必须逐位相等。</item>
/// <item>只认 10 维；其它长度（含 388 维布局）当场抛，不静默落先验。</item>
/// </list>
/// </summary>
public class BardTuningTests
{
    [Fact]
    public void PriorEqualsTheConstantsThatWereHardcodedBefore()
    {
        var prior = BardTuning.Prior;
        Assert.Equal(2f, prior.PartyBuffWeight);
        Assert.Equal(8_000L, prior.DotRefreshWindowMs);
        Assert.Equal(1.216f, prior.DotRefreshRatio);
        Assert.Equal(5_000L, prior.ApexHoldForWindowMs);
        Assert.Equal(200L, prior.PitchPerfectSlackMs);
        Assert.Equal(250L, prior.WindowGateLeadMs);
        Assert.Equal(0.04f, prior.WindowDeadZone);
        Assert.Equal(35f, prior.SoulVoiceOverflowPrice);
        Assert.Equal(140f, prior.RepertoireOverflowPrice);
        Assert.Equal(4, prior.OgcdSetBranches);

        // 字段初始值 = 先验：`new BardTuning()` 与 `Prior` 是同一份。
        Assert.Equal(prior, new BardTuning());
        Assert.Equal(BardTuning.Count, prior.ToWeights().Length);
    }

    [Fact]
    public void TenValueGenomeRoundTripsThroughToWeights()
    {
        var tuning = BardTuning.Prior with
        {
            PartyBuffWeight = 3.5f,
            DotRefreshWindowMs = 12_000L,
            DotRefreshRatio = 1.3f,
            ApexHoldForWindowMs = 2_500L,
            PitchPerfectSlackMs = 400L,
            WindowGateLeadMs = 500L,
            WindowDeadZone = 0.1f,
            SoulVoiceOverflowPrice = 80f,
            RepertoireOverflowPrice = 200f,
            OgcdSetBranches = 2,
        };

        var weights = tuning.ToWeights();
        Assert.Equal(BardTuning.Count, weights.Length);
        Assert.Equal(tuning, BardTuning.FromWeights(weights));

        // 逐位往返：整数字段按 float 落盘再读回不丢精度，两个方向都是同一组 float。
        Assert.Equal(weights, BardTuning.FromWeights(weights).ToWeights());
    }

    [Fact]
    public void PolicyTakesItsValuationFromTheTuning()
    {
        Assert.Equal(BardTuning.Prior, BardPolicy.Create(BardTuning.Prior).Tuning);
        Assert.Equal(BardTuning.Prior, BardPolicy.Create(BardTuning.Prior.ToWeights()).Tuning);

        // 先验路径：FromTuning(Prior) 与旧 8 维先验逐字段相同（零回退的另一半）。
        Assert.Equal(BardValuation.Prior, BardValuation.FromTuning(BardTuning.Prior));

        var widened = BardValuation.FromTuning(BardTuning.Prior with { DotRefreshWindowMs = 12_000L });
        Assert.Equal(12_000L, widened.DotRefreshWindowMs);
        Assert.Equal(45_000L, widened.SongOpportunityDivisorMs);
        Assert.Equal(60f, widened.SameSongReprice);
        Assert.Equal(7f, widened.ApexSlope);
        Assert.Equal(140f, widened.ApexFloor);
        Assert.Equal(700f, widened.ApexCap);
        Assert.Equal(1f, widened.BurstSwitchScale);
        Assert.Equal(30_000L, widened.PartyBuffLookaheadMs);

        // 夹取只在这里做一次：3 000..15 000。
        Assert.Equal(
            3_000L,
            BardValuation.FromTuning(BardTuning.Prior with { DotRefreshWindowMs = 0L }).DotRefreshWindowMs);
        Assert.Equal(
            15_000L,
            BardValuation.FromTuning(BardTuning.Prior with { DotRefreshWindowMs = 60_000L }).DotRefreshWindowMs);
    }

    // `default(BardTuning)` 是结构体零值，不是先验；生产构造必须把它归一成先验，
    // 否则 DoT 刷新窗会被夹到下限 3 000，静默改估值。
    [Fact]
    public void PolicyNormalizesDefaultTuningToThePrior()
    {
        Assert.Equal(BardTuning.Prior, BardPolicy.Create(default(BardTuning)).Tuning);
        Assert.Equal(BardTuning.Prior, BardPolicy.Create(new float[BardTuning.Count]).Tuning);
    }

    // 旧入口只接受 10 维基因组。null、空与其它长度都必须当场报错，不静默落先验。
    [Fact]
    public void PolicyRejectsNullAndUnknownWeightLengths()
    {
        Assert.Throws<ArgumentNullException>(() => BardPolicy.Create((float[])null!));
        Assert.Throws<ArgumentException>(() => BardPolicy.Create(new float[BardTuning.Count - 1]));
        Assert.Throws<ArgumentException>(() => BardPolicy.Create(new float[BardTuning.Count + 1]));
        Assert.Throws<ArgumentException>(() => BardPolicy.Create(new float[100]));
    }

    // `FromWeights` 只认 10 维；其它长度没有可验证的映射，一律抛。
    [Fact]
    public void FromWeightsRejectsUnknownLengths()
    {
        Assert.Throws<ArgumentException>(() => BardTuning.FromWeights(default));
        Assert.Throws<ArgumentException>(() => BardTuning.FromWeights(new float[BardTuning.Count - 1]));
        Assert.Throws<ArgumentException>(() => BardTuning.FromWeights(new float[BardTuning.Count + 1]));
        Assert.Throws<ArgumentException>(() => BardTuning.FromWeights(new float[BardTuning.Count * 2]));
    }

    // 基因组顺序是训练器与包之间的约定：用字面下标钉住，防止以后重排字段。
    [Fact]
    public void TenValueGenomeOrderIsPinnedByLiteralIndexes()
    {
        var weights = BardTuning.Prior.ToWeights();
        Assert.Equal(2.0f, weights[0]);
        Assert.Equal(8_000f, weights[1]);
        Assert.Equal(1.216f, weights[2]);
        Assert.Equal(5_000f, weights[3]);
        Assert.Equal(200f, weights[4]);
        Assert.Equal(250f, weights[5]);
        Assert.Equal(0.04f, weights[6]);
        Assert.Equal(35f, weights[7]);
        Assert.Equal(140f, weights[8]);
        Assert.Equal(4f, weights[9]);
    }
}

