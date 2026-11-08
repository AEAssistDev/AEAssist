using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// **伶牙俐齿安全层**：把"再晚就补不到原来那份"的尾部保护从决策里独立出来。
/// 这一层是**用户设置驱动、不训练**的：它回答"多早开始补"，不回答"补得对不对"（后者归
/// <see cref="BardExpectedGain"/> 的即时收益算术）。触发时
/// <see cref="BardTwoLayerResolver"/> 在 GCD lane 上**直接改判**成伶牙俐齿，不让 L1 的 Gain 投票——
/// 这是"必须补"与"可以补"的区别。
/// 判据两条：① 军神期间两条 DoT 里较短的那条 ≤ 安全冗余；② 三件爆发 buff 里最后掉的那件 ≤ 安全冗余，
/// 且身上那份 DoT 快照还比此刻的倍率低。安全冗余是**用户设置项**（`BardAiSettings.IronJawsSafety`，
/// 默认 2 秒、0–5 秒），不进训练空间：用少量确定性收益换尾部保护，按 `Selection` 调它只会把默认值推向 0。
/// </summary>
public static class BardSafetyPolicy
{
    /// <summary>
    /// 伶牙俐齿安全冗余的默认值（毫秒）：**用户可调**（`BardAiSettings.IronJawsSafety`，默认 2 秒）。
    /// </summary>
    public const long DefaultIronJawsSafetyMs = 2_000;

    /// <summary>
    /// **这一拍必须补 DoT**（不只是"可以补"）：判据是"再晚就补不到原来那份"——两条 DoT 里较短的那条
    /// 只剩 ≤ 一个 GCD（军神段用用户设置的冗余，因为 Army's Muse 把 GCD 压短，机器 / 网络 / 断帧还会
    /// 再吃一截）。
    /// <para>
    /// **这里不做快照刷新**（2026-11-09 改）：旧实现还有一条"爆发窗收尾时按剩余 buff 的倍率重拍"的
    /// 强制，实测它在 Finale 只剩 0.9 秒、DoT 还剩 20 秒时就触发，等于**用 20 秒的 DoT 换一次倍率
    /// 1.15→1.29 的提速**——按 L1 的即时收益算术这是纯亏（`dot-clip-per-min` 从参考 10.7 顶到 26.9，
    /// 爆发窗内的 GCD 还被它挤掉）。快照刷新是**收益问题**，交给 `BardExpectedGain` 投票；安全层只
    /// 回答"不掉 DoT"。
    /// </para>
    /// </summary>
    /// <param name="state">这一拍的状态（读 DoT 剩余与歌）。</param>
    /// <param name="safetyMs">安全冗余（毫秒）；≤ 0 表示关掉这条强制。</param>
    public static bool MustRefresh(in BardState state, long safetyMs)
    {
        if (safetyMs <= 0 || state.CausticRemainingMs <= 0 || state.StormRemainingMs <= 0)
            return false;

        // **终局爆发**：主目标 20 秒内就死，新的 DoT 跳不回本，别把 GCD 花在补 DoT 上。
        if (state.InFinalBurst)
            return false;

        var low = Math.Min(state.CausticRemainingMs, state.StormRemainingMs);

        // ① **任何歌：离到期 ≤ 一个 GCD（3 秒）就强制补**。
        //
        // 掉一条 DoT 的代价不是"少几跳"，而是**两个 GCD 重铺**（还要重新上快照），而提前一跳只亏
        // 60~75 威力。真机 2026-11-08 的 150 秒木桩就是这么掉的：DoT 在爆发窗里到期，L1 先打
        // 返场余音，之后 `stormbite` / `caustic-bite` 各补一次（用户第 1 条）。
        // 军神段（Army's Muse 把 GCD 压短）用用户设置的冗余判，见 ①b。
        if (low <= Math.Max(safetyMs, BardDotRefreshGate.RefreshDeadlineMs))
            return true;

        // ①b 军神期间：GCD 变短，机器/网络/断帧还会再吃一截，按用户设置的冗余（默认 2 秒）判。
        return state.Song == BardSong.ArmysPaeon && low <= safetyMs;
    }

    /// <summary>
    /// **设置秒数 → 安全冗余毫秒**：夹到 0–5 秒再四舍五入。非有限值（`NaN` / `±Infinity`）与非正数
    /// 一律按 0（= 关掉这条强制）。
    /// </summary>
    /// <param name="seconds">用户设置里的秒数。</param>
    public static long ClampSafetyMs(double seconds) =>
        double.IsFinite(seconds) && seconds > 0d
            ? (long)Math.Round(Math.Clamp(seconds, 0d, 5d) * 1000d)
            : 0L;
}

