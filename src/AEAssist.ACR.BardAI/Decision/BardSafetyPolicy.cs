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
    /// **这一拍必须补 DoT**（不只是"可以补"）：两个场景各自是"再晚就补不到原来那份"。
    /// <list type="number">
    /// <item>**军神期间**：两条 DoT 里较短的那条只剩 ≤ <paramref name="safetyMs"/>。Army's Muse
    /// 把 GCD 压短；模型里的"还剩 2 秒"在真机上会被机器 / 网络 / 断帧吃掉一截。</item>
    /// <item>**爆发窗收尾**：三件增伤 buff 里**最后掉的那件**只剩 ≤ <paramref name="safetyMs"/>，而身上
    /// 那份 DoT 快照还比此刻的倍率低——现在重拍，那 15 跳就都按窗里的倍率结算；等 buff 掉了再刷，
    /// 拍进去的是更低的倍率，等于白花一个 GCD。快照已经不比此刻低时不补：同样是纯亏。</item>
    /// </list>
    /// </summary>
    /// <param name="state">这一拍的状态（读剩余与快照倍率）。</param>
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
        if (state.Song == BardSong.ArmysPaeon && low <= safetyMs)
            return true;

        var lastBuff = Math.Max(
            state.RagingRemainingMs,
            Math.Max(state.BattleVoiceRemainingMs, state.RadiantFinaleRemainingMs));
        if (lastBuff <= 0 || lastBuff > safetyMs)
            return false;
        return BardDamageModel.CurrentMultiplier(in state) > state.CausticSnapshotMultiplier
            || BardDamageModel.CurrentMultiplier(in state) > state.StormSnapshotMultiplier;
    }

    /// <summary>
    /// **三件增伤 buff 同时在场的开头必须重拍一次 DoT**（用户 2026-11-08 第 2 条）。
    ///
    /// <para>
    /// DoT 的快照倍率在刷新那一刻定格，之后整段 45 秒都按它结算；所以三件齐了不重拍，等于整段窗
    /// 里的跳伤都按旧倍率走。真机 2026-11-08 的 150 秒木桩里，猛者/战斗之声/光明神在 10:01:05–07
    /// 齐了，而两条 DoT 在 10:01:10 掉光、被手动重铺两个 GCD——正是"等最后一件快掉才补"这条判据的
    /// 残留形状（它只在窗尾 2 秒触发）。
    /// </para>
    /// <para>
    /// **只需要一次**：刷新之后快照 = 此刻倍率，判据自然不再成立；若 BV/光明神稍后到齐让倍率再涨，
    /// 会再触发一次，那也是对的（那是更高的一份快照）。倍率差不值得花一个 GCD 时不触发——
    /// 门槛沿用 DoT 估值那份 <see cref="BardDotValuation.RefreshRatioThreshold"/>，与续期门同源。
    /// </para>
    /// <para>
    /// 两条 DoT 必须都在：掉了一条时应该先把它挂回去，那是 <see cref="BardDotRefreshGate"/> /
    /// L1 估值的事，不是"重拍"。
    /// </para>
    /// </summary>
    /// <param name="state">这一拍的状态（读三件 buff 剩余与两条 DoT 快照）。</param>
    public static bool MustRefreshInBurstWindow(in BardState state)
    {
        if (state.CausticRemainingMs <= 0 || state.StormRemainingMs <= 0)
            return false;

        // 三件必须**同时在场**：少一件时倍率还没到位，重拍只会吃掉一个更值钱的 GCD。
        if (state.RagingRemainingMs <= 0
            || state.BattleVoiceRemainingMs <= 0
            || state.RadiantFinaleRemainingMs <= 0)
            return false;

        var multiplierNow = BardDamageModel.CurrentMultiplier(in state);
        var bestSnapshot = Math.Max(state.CausticSnapshotMultiplier, state.StormSnapshotMultiplier);
        return multiplierNow >= bestSnapshot * BardDotValuation.RefreshRatioThreshold;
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

