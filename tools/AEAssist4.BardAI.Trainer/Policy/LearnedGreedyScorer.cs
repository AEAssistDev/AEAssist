using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Pi0;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// 贪心打分器（不训练）：收益 = 动作的**即时直接威力**，不做积攒、溢出预测或爆发规划。
/// DoT 按 P0 等价口径：施加 = 本体 + 满跳 × 单跳；刷新 = 本体 + <see cref="BardDotValuation.RefreshGainPotency"/>
/// （新 15 跳 − 被顶替的剩余等价威力，已扣掉反事实基线）。伶牙俐齿用 <see cref="BardDotValuation.RefreshEquivalentPotency"/>。
/// 威力映射按游戏动作 id 复刻 `SimulatedActionSpec` 的威力表（PitchPerfect 按诗心、绝峰箭按灵魂之声、纷乱箭 16494/36974/98/7409）。
/// <see cref="BardDotValuation.RefreshGainPotency"/> 已按 M 归一到基础威力尺度（÷M），与直伤的基础威力可直接比较。
/// </summary>
public static class LearnedGreedyScorer
{
    // 绝峰箭：灵魂之声 20 → 140，每 +1 点 +7，封顶 700（客户端说明，与 BardLinearPotencyScalings 一致）。
    private const int ApexFieldBase = 20;
    private const float ApexPotencyAtBase = 140f;
    private const float ApexPotencyPerPoint = 7f;
    private const float ApexPotencyMax = 700f;

    // 纷乱箭下的威力覆盖（与 SimulatedActionSpec.BardPotencyScalings 同口径）：影噬箭 200 → 300。
    private const uint ShadowbiteId = 16494;
    private const float ShadowbiteUnderStraight = 300f;

    // 纷乱箭下辉煌箭（7409）打 3 段（BardHitScalings）。
    private const uint RefulgentArrowId = 7409;
    private const float StraightHits = 3f;

    /// <summary>
    /// 按动作打分。收益单位：威力（DoT 为等价威力）。无直接威力的动作（爆发开关、歌、防御）表里为 0，从不被选。
    /// </summary>
    public static float ValueOf(BardAction action, in LearnedGreedyInputs inputs)
    {
        var potency = BardActions.Of(action).BasePotency;
        switch (action)
        {
            case BardAction.CausticBite:
                return potency + CausticDotValue(in inputs);
            case BardAction.Stormbite:
                return potency + StormDotValue(in inputs);
            case BardAction.IronJaws:
                // 伶牙俐齿：本体 100 + 两条在场 DoT 各自的刷新增益（不在场的那条计 0）。
                return BardDotValuation.RefreshEquivalentPotency(
                    inputs.CausticTicks, inputs.StormTicks, inputs.Multiplier, inputs.CausticSnapshot, inputs.StormSnapshot);
            case BardAction.ApexArrow:
                if (inputs.SoulVoice < ApexFieldBase)
                    return potency;
                return Math.Clamp(ApexPotencyAtBase + (ApexPotencyPerPoint * (inputs.SoulVoice - ApexFieldBase)), ApexPotencyAtBase, ApexPotencyMax);
            case BardAction.PitchPerfect:
                return BardDamageModel.PitchPerfectPotency(inputs.Repertoire);
            default:
                return PotencyByGameId(action, potency, in inputs);
        }
    }

    /// <summary>GCD 车道：取收益最高者（并列取先出现者）；没有候选返回 null。</summary>
    public static BardAction? PickGcd(IReadOnlyList<(BardAction Action, float Value)> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        BardAction? best = null;
        var bestValue = float.NegativeInfinity;
        foreach (var (action, value) in candidates)
        {
            if (value > bestValue)
            {
                best = action;
                bestValue = value;
            }
        }

        return best;
    }

    /// <summary>
    /// oGCD 车道：最优收益 ≤ 0（或没有候选）时返回 null，表示选 NONE；否则返回收益最高者（并列取先出现者）。
    /// </summary>
    public static BardAction? PickOgcd(IReadOnlyList<(BardAction Action, float Value)> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        BardAction? best = null;
        var bestValue = 0f;
        foreach (var (action, value) in candidates)
        {
            if (value > bestValue)
            {
                best = action;
                bestValue = value;
            }
        }

        return best;
    }

    // 烈毒咬：不在场 = 本体 + 满跳 × 单跳（新 DoT 的等价威力）；在场 = 本体 + 刷新增益（只算烈毒咬自己那份）。
    private static float CausticDotValue(in LearnedGreedyInputs inputs)
    {
        if (inputs.CausticTicks <= 0)
            return BardDotValuation.DotFullTicks * BardDotValuation.CausticTickPotency;
        return BardDotValuation.RefreshGainPotency(
            inputs.CausticTicks, 0, inputs.Multiplier, inputs.CausticSnapshot, 1f);
    }

    // 狂风蚀：不在场 = 本体 + 满跳 × 单跳；在场 = 本体 + 刷新增益（只算狂风蚀自己那份）。
    private static float StormDotValue(in LearnedGreedyInputs inputs)
    {
        if (inputs.StormTicks <= 0)
            return BardDotValuation.DotFullTicks * BardDotValuation.StormTickPotency;
        return BardDotValuation.RefreshGainPotency(
            0, inputs.StormTicks, inputs.Multiplier, 1f, inputs.StormSnapshot);
    }

    // 纷乱箭相关的按游戏 id 覆盖；纷乱箭不在身上时一律退回表中基础威力。
    private static float PotencyByGameId(BardAction action, float potency, in LearnedGreedyInputs inputs)
    {
        if (!inputs.Status128 || !Pi0Candidates.TryGameId(action, out var gameId))
            return potency;
        if (gameId == ShadowbiteId)
            return ShadowbiteUnderStraight;
        if (gameId == RefulgentArrowId)
            return potency * StraightHits;
        return potency;
    }
}

