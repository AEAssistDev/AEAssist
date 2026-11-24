using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>爆发药：玩家在宿主里配了药，就在每个爆发窗头喝一瓶。</summary>
/// <para>药水没有威力，收益是 30 秒的 10% 增伤，L1 的即时收益算术给不出正数（目录里甚至没有它——<c>CanonicalId = 0</c>，具体哪瓶由宿主按配置解析），
/// 所以和防御规则、到点切歌同一形状：外部意图用硬规则接管，不进 L1 候选域。</para>
/// <para>时机：双团辅已经开出来之后再喝。药 30 秒够覆盖剩下的 15 秒窗，而「双团辅那一格」的两个插槽必须留给战斗之声 + 光明神，
/// 药占掉一个就把双团辅推后一个 GCD、整条起手就散了。错过窗头（药在 CD）时，只要双团辅还剩 <see cref="WindowTailMs"/> 以上也补喝。</para>
/// <para>没配药 = 不喝：宿主解析不出物品 id（<c>ResolvedId</c> 为 null）时这里一律返回 false，所以不需要作者侧的「用药」开关。</para>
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

        // 两件团辅都已落地才喝：双团辅那一格要连着开（两个插槽占满），药抢中间那个槽就把光明神推到下一个 GCD，「双 buff 对齐」立刻散掉。
        if (state.BattleVoiceRemainingMs <= 0 || state.RadiantFinaleRemainingMs <= 0)
            return false;

        // 只剩尾巴时不喝（喝了也只覆盖个位数 GCD）。
        return state.BattleVoiceRemainingMs >= WindowTailMs;
    }
}
