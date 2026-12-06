using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>诗人内核对发动率增益的定价：把「这一刻直伤按多少倍期望结算」集中到一处。</summary>
/// <para>发动率表与世界侧 <c>SimulatedActionSpecs.BardRateModifiers</c> 同源；直伤定价用绝对系数，DoT 快照在施加时锁定发动率、不走这里。</para>
public static class BardRateModifiers
{
    /// <summary>战斗之声：直击发动率 +20%（20 秒，团辅）。</summary>
    public const uint BattleVoice = BardJobStatusIds.BattleVoice;

    /// <summary>放浪神的小步舞曲：暴击发动率 +2%（45 秒，团辅）。</summary>
    public const uint WanderersMinuet = BardJobStatusIds.WanderersMinuet;

    /// <summary>军神的赞美歌：直击发动率 +3%（45 秒，团辅）。</summary>
    public const uint ArmysPaeon = BardJobStatusIds.ArmysPaeon;

    /// <summary>裸装 100 级的暴击发动率。</summary>
    public const float BaseCriticalRate = 0.05f;

    /// <summary>裸装 100 级的暴击倍率。</summary>
    public const float CriticalMultiplier = 1.4f;

    /// <summary>裸装 100 级的直击发动率。</summary>
    public const float BaseDirectRate = 0f;

    /// <summary>直击倍率固定 1.25，直击属性只加发动率。</summary>
    public const float DirectMultiplier = 1.25f;

    /// <summary>战斗之声给出的直击发动率增量。</summary>
    public const float BattleVoiceDirectBonus = 0.20f;

    /// <summary>放浪神的小步舞曲给出的暴击发动率增量。</summary>
    public const float WanderersMinuetCriticalBonus = 0.02f;

    /// <summary>军神的赞美歌给出的直击发动率增量。</summary>
    public const float ArmysPaeonDirectBonus = 0.03f;

    /// <summary>状态给出的暴击发动率增量；不在表里返回 0。</summary>
    public static float CriticalRateBonusOf(uint statusId) => statusId switch
    {
        WanderersMinuet => WanderersMinuetCriticalBonus,
        _ => 0f
    };

    /// <summary>状态给出的直击发动率增量；不在表里返回 0。</summary>
    public static float DirectRateBonusOf(uint statusId) => statusId switch
    {
        BattleVoice => BattleVoiceDirectBonus,
        ArmysPaeon => ArmysPaeonDirectBonus,
        _ => 0f
    };

    /// <summary>这一刻的绝对暴击/直击发动率（含裸装基准，钳在 0..1），供直伤定价与 DoT 快照取数。</summary>
    public static void RatesAt(in PlannerState state, long atMs, out float criticalRate, out float directRate)
    {
        var critical = BaseCriticalRate;
        var direct = BaseDirectRate;

        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (!slot.IsUsed)
                continue;

            // 已过期的状态不算，与世界侧 `AdvanceStatuses` 到点即清同一口径。
            if (slot.HasKnownExpiry && atMs >= slot.ExpiresAtMs)
                continue;

            critical += CriticalRateBonusOf(slot.StatusId);
            direct += DirectRateBonusOf(slot.StatusId);
        }

        criticalRate = Math.Clamp(critical, 0f, 1f);
        directRate = Math.Clamp(direct, 0f, 1f);
    }

    /// <summary>这一刻的绝对期望伤害系数：<c>(1 + 暴击率 × 0.4) × (1 + 直击率 × 0.25)</c>。</summary>
    public static float ExpectedFactorAt(in PlannerState state, long atMs)
    {
        RatesAt(in state, atMs, out var criticalRate, out var directRate);
        return ExpectedFactor(criticalRate, directRate);
    }

    // 一份 (暴击率, 直击率) 下的期望伤害系数，与世界侧同形。
    private static float ExpectedFactor(float criticalRate, float directRate) =>
        (1f + (criticalRate * (CriticalMultiplier - 1f)))
        * (1f + (directRate * (DirectMultiplier - 1f)));
}
