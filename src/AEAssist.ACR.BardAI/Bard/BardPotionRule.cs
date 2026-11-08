using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// **爆发药**：玩家在宿主里配了药，就在每个爆发窗头喝一瓶。
///
/// <para>
/// 药水没有威力，收益是 30 秒的 10 % 增伤，L1 的即时收益算术给不出正数（`BardActions` 的目录里
/// 甚至没有它——`CanonicalId = 0`，具体哪瓶由宿主按玩家配置解析）。所以这里和防御规则、到点切歌
/// 同一形状：**外部意图用硬规则接管**，不进 L1 候选域。
/// </para>
///
/// <para>
/// 时机：**双团辅已经开出来之后**再喝。药水 30 秒，足够覆盖剩下的 15 秒窗；而"双团辅那一格"的两个
/// 插槽必须留给战斗之声 + 光明神——药占掉一个，双团辅就被推后一个 GCD，整条起手就散了（2026-11-08
/// 真机与训练器都复现过：药在 GCD2 抢了槽，BV/RF 被推到 GCD3，猛者与双团辅之间空出两格）。
/// 错过窗头（药在 CD）时，只要双团辅还剩 <see cref="WindowTailMs"/> 以上也补喝，别把整瓶药带进棺材。
/// </para>
///
/// <para>
/// **没配药 = 不喝**：宿主解析不出物品 id（`ResolvedId` 为 null）时这里一律返回 false，
/// 所以不需要作者侧的"用药"开关——配置本身就是开关。
/// </para>
/// </summary>
public static class BardPotionRule
{
    /// <summary>双团辅还剩这么久以上时补喝（15 秒的窗，留 10 秒才划算）。</summary>
    public const long WindowTailMs = 10_000;

    /// <summary>玩家配了药、且此刻还没进 CD（背包有货 + 复唱转好）。</summary>
    public static bool IsConfigured(in ActionStateSnapshot? potion) =>
        potion is
        {
            Availability: Availability.Available,
            IsUnlocked: true,
            IsUsable: true,
            ResolvedId: not (null or 0u)
        };

    /// <summary>这一帧要不要喝药。</summary>
    public static bool ShouldDrink(in BardState state, in ActionStateSnapshot? potion)
    {
        if (state.IsDead || state.HasPotionBuff)
            return false;
        if (!IsConfigured(in potion))
            return false;

        // **两件团辅都已落地**才喝：双团辅那一格要连着开（战斗之声 + 光明神占满两个插槽），
        // 药抢中间那个槽，光明神就会被推到下一个 GCD——"双 buff 对齐"立刻散掉。
        if (state.BattleVoiceRemainingMs <= 0 || state.RadiantFinaleRemainingMs <= 0)
            return false;

        // 只剩尾巴时不喝（喝了也只覆盖个位数 GCD）。
        return state.BattleVoiceRemainingMs >= WindowTailMs;
    }
}
