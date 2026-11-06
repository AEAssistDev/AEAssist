extern alias bardai;

using AEAssist4.BardAI.Trainer.Policy;
using Xunit;
using BardAction = bardai::AEAssist.ACR.BardAI.Ai.BardAction;
using BardDotValuation = bardai::AEAssist.ACR.BardAI.Ai.BardDotValuation;

namespace AEAssist4.BardAI.Fidelity;

/// <summary>
/// 贪心基线的单元门禁：(a) DoT 刷新收益 = 新值 − 被顶替值（手算例，P0 口径）；(b) oGCD 车道在所有收益 ≤ 0 时选 NONE。
/// </summary>
public sealed class LearnedGreedyTests
{
    // (a) 烈毒咬刷新：n = 10 跳在场，快照 1.0，当前增伤 M = 1.2，狂风蚀不在场。
    // 手算（P0 口径）：gain = tick × [15·M − n·M_old − (15 − n)] / M = 20 × [18 − 10 − 5] / 1.2 = 50。
    // 等价威力 = 伶牙俐齿本体 100 + 50 = 150；烈毒咬直伤 = 本体 150 + 50 = 200。
    [Fact]
    public void CausticRefreshGainIsNewMinusReplacedByHandCalculation()
    {
        const float M = 1.2f;
        var gain = BardDotValuation.RefreshGainPotency(causticTicks: 10, stormTicks: 0, mNow: M, mCausticOld: 1f, mStormOld: 1f);
        Assert.Equal(50f, gain, precision: 3);

        var equivalent = BardDotValuation.RefreshEquivalentPotency(causticTicks: 10, stormTicks: 0, mNow: M, mCausticOld: 1f, mStormOld: 1f);
        Assert.Equal(150f, equivalent, precision: 3);

        var inputs = new LearnedGreedyInputs(
            CausticTicks: 10, StormTicks: 0, CausticSnapshot: 1f, StormSnapshot: 1f, Multiplier: M, Repertoire: 0, SoulVoice: 0, Status128: false);
        Assert.Equal(200f, LearnedGreedyScorer.ValueOf(BardAction.CausticBite, in inputs), precision: 3);
    }

    // (a') 不在场时烈毒咬施加 = 本体 150 + 满跳 15 × 20 = 450；无增伤与快照时与此一致。
    [Fact]
    public void CausticApplyValueIsBodyPlusFullTicksWhenAbsent()
    {
        var inputs = new LearnedGreedyInputs(
            CausticTicks: 0, StormTicks: 0, CausticSnapshot: 1f, StormSnapshot: 1f, Multiplier: 1f, Repertoire: 0, SoulVoice: 0, Status128: false);
        Assert.Equal(450f, LearnedGreedyScorer.ValueOf(BardAction.CausticBite, in inputs), precision: 3);
    }

    // (b) oGCD 车道：所有候选收益 ≤ 0 时选 NONE（返回 null）；存在正收益时选其中最高者。
    [Fact]
    public void OgcdLaneChoosesNoneWhenEveryValueIsNonPositive()
    {
        var candidates = new List<(BardAction Action, float Value)>
        {
            (BardAction.BattleVoice, 0f),
            (BardAction.RagingStrikes, -5f),
            (BardAction.PitchPerfect, 0f),
        };
        Assert.Null(LearnedGreedyScorer.PickOgcd(candidates));

        var withPositive = new List<(BardAction Action, float Value)>
        {
            (BardAction.HeartbreakShot, 180f),
            (BardAction.EmpyrealArrow, 260f),
            (BardAction.PitchPerfect, 0f),
        };
        Assert.Equal(BardAction.EmpyrealArrow, LearnedGreedyScorer.PickOgcd(withPositive));
    }

    // (b') 空候选也记为 NONE（oGCD 车道没有任何就绪动作）。
    [Fact]
    public void OgcdLaneChoosesNoneForEmptyCandidates()
    {
        Assert.Null(LearnedGreedyScorer.PickOgcd(new List<(BardAction Action, float Value)>()));
    }
}
