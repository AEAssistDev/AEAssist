using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **伶牙俐齿安全层**：把"再晚就补不到原来那份"的尾部保护从搜索 / 决策里独立出来。
/// 这一层是**用户设置驱动、不训练**的：它回答"多早开始补"，不回答"补得对不对"（后者归
/// <see cref="BardDotValuation"/> 与束搜索）。触发时 <see cref="BardDecisionLoop"/> 在 GCD lane 上
/// **直接改判**成伶牙俐齿，不再让束搜索投票——这是"必须补"与"可以补"的区别。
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
    /// <param name="state">这一拍打之前的投影状态（判倍率用）。</param>
    /// <param name="safetyMs">安全冗余（毫秒）；≤ 0 表示关掉这条强制。</param>
    public static bool MustRefresh(in BardRollout roll, in BardState state, long safetyMs)
    {
        if (safetyMs <= 0 || roll.CausticRemainingMs <= 0 || roll.StormRemainingMs <= 0)
            return false;

        var low = roll.CausticRemainingMs < roll.StormRemainingMs
            ? roll.CausticRemainingMs
            : roll.StormRemainingMs;
        if (roll.Song == BardSong.ArmysPaeon && low <= safetyMs)
            return true;

        // 收尾：三件里最后掉的那件 ≤ 安全冗余（只有一件在时它就是"最后一件"）。
        var lastBuff = Math.Max(roll.RagingRemainingMs, Math.Max(roll.BattleVoiceRemainingMs, roll.RadiantFinaleRemainingMs));
        if (lastBuff <= 0 || lastBuff > safetyMs)
            return false;
        var mNow = BardDamageModel.CurrentMultiplier(in state);
        return mNow > roll.CausticSnapshotMultiplier || mNow > roll.StormSnapshotMultiplier;
    }

    /// <summary>
    /// **这一拍必须补 DoT**：与 <see cref="MustRefresh(in BardRollout, in BardState, long)"/> 同一组判据，
    /// 但直接读当帧的 <see cref="BardState"/>。
    ///
    /// <para>
    /// 两层链路里没有 rollout：L1 只对"这一发立刻兑现多少"定价，不模拟未来格。所以安全层改成读帧上
    /// 已经有的四个剩余（两条 DoT + 三件爆发里最后掉的那件）和两条快照倍率——它们在根 rollout 上
    /// 与 <see cref="BardRollout.Start"/> 铺进去的值逐位相同，两条路径因此不会给出相反答案。
    /// </para>
    /// </summary>
    /// <param name="state">这一拍的状态（读剩余与快照倍率）。</param>
    /// <param name="safetyMs">安全冗余（毫秒）；≤ 0 表示关掉这条强制。</param>
    public static bool MustRefresh(in BardState state, long safetyMs)
    {
        if (safetyMs <= 0 || state.CausticRemainingMs <= 0 || state.StormRemainingMs <= 0)
            return false;

        var low = Math.Min(state.CausticRemainingMs, state.StormRemainingMs);
        if (state.Song == BardSong.ArmysPaeon && low <= safetyMs)
            return true;

        var lastBuff = Math.Max(
            state.RagingRemainingMs,
            Math.Max(state.BattleVoiceRemainingMs, state.RadiantFinaleRemainingMs));
        if (lastBuff <= 0 || lastBuff > safetyMs)
            return false;
        var mNow = BardDamageModel.CurrentMultiplier(in state);
        return mNow > state.CausticSnapshotMultiplier || mNow > state.StormSnapshotMultiplier;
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
