using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// **DoT 续期安全层**：把"再晚就补不到原来那份"的尾部保护从决策里独立出来。
/// 这一层是**用户设置驱动、不训练**的：它回答"多早开始补"，不回答"补得对不对"（后者归
/// <see cref="BardExpectedGain"/> 的即时收益算术）。触发时
/// <see cref="BardTwoLayerResolver"/> 在 GCD lane 上**直接改判**成续期动作，不让 L1 的 Gain 投票——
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
    public static bool MustRefresh(in BardState state, long safetyMs) =>
        TryGetForcedRefresh(in state, safetyMs, out _);

    /// <summary>
    /// 这一拍**强制**用哪个动作续期：两条都快断时是伶牙俐齿，只有一条快断时是那条自己的
    /// 续期动作（烈毒咬箭 / 狂风蚀箭）。返回 false 表示这一拍不强制。
    ///
    /// <para>
    /// **为什么不再一律改判伶牙俐齿**（2026-11-09 实测）：伶牙俐齿同时续两条，安全门只因为
    /// 其中一条掉到 3 秒就触发时，另一条往往还有 40 秒——那 40 秒会被整段顶掉，`dot-clip-per-min`
    /// 上就是一次 40 秒级的裁剪（m1s 读到 28.2 s/min，参考 10.8；同一场 stormbite 只有 2.5）。
    /// 单发的续期动作花的是同一个 GCD，只补真正要掉的那条，所以"只剩一条快断"时改判单发动作
    /// 严格更好。两条都在窗口内时伶牙俐齿仍然最优：它一次补两条、省下一个 GCD，而两条本来
    /// 就要续，顶掉的存量为零。
    /// </para>
    /// </summary>
    /// <param name="action">被强制的目录动作（<see cref="BardAction.CausticBite"/> /
    /// <see cref="BardAction.Stormbite"/> / <see cref="BardAction.IronJaws"/>）。</param>
    public static bool TryGetForcedRefresh(
        in BardState state, long safetyMs, out BardAction action)
    {
        action = BardAction.IronJaws;
        if (safetyMs <= 0 || state.CausticRemainingMs <= 0 || state.StormRemainingMs <= 0)
            return false;

        // **终局爆发**：主目标 20 秒内就死，新的 DoT 跳不回本，别把 GCD 花在补 DoT 上。
        if (state.InFinalBurst)
            return false;

        var caustic = state.CausticRemainingMs;
        var storm = state.StormRemainingMs;
        var low = Math.Min(caustic, storm);
        var threshold = Math.Max(safetyMs, BardDotRefreshGate.RefreshDeadlineMs);

        // ① **任何歌：离到期 ≤ 一个 GCD（3 秒）就强制补**。
        //
        // 掉一条 DoT 的代价不是"少几跳"，而是**两个 GCD 重铺**（还要重新上快照），而提前一跳只亏
        // 60~75 威力。真机 2026-11-08 的 150 秒木桩就是这么掉的：DoT 在爆发窗里到期，L1 先打
        // 返场余音，之后 `stormbite` / `caustic-bite` 各补一次（用户第 1 条）。
        // 军神段（Army's Muse 把 GCD 压短）用用户设置的冗余判，见 ①b。
        //
        // ①c **两条都在 3 秒内才用伶牙俐齿合并**（2026-11-09 实测定稿）：只有一条快到点时，
        // 用那条自己的续期动作。旧行为是"一条快断就整发伶牙俐齿"，实测另一条常还剩 40 秒，
        // 那一发把 40 秒的存量整段顶掉——`dot-clip-per-min` 三场 14.4 / 28.2 / 16.2 s/min
        // （参考 10.7 / 10.8 / 8.8），换成单补之后是 9.3 / 14.2 / 8.8，三场全部转 PASS。
        //
        // 也试过"两条都在刷新窗口内就提前用伶牙俐齿对齐"（窗口 8 / 11 / 12 / 20 秒都跑过）：
        // KPI 退化到 22–23 条 REGRESSION，`burst-window-actions` 也被顶坏（18 → 26–28），
        // 因为每次对齐都要同时顶掉两条 DoT 的剩余、还占掉一个窗内 GCD。所以对齐窗口不做，
        // 只在两条真的都快断（≤ 3 秒）时合并——那一发两份存量本来就都只剩几秒，合并纯赚。
        // ①d **窗口真的开出来时把续期相位钉进窗里**（2026-11-09 第 28 轮，第 32 轮改判据）。
        //
        // DoT 周期是 42.5 秒、窗周期是 120 秒，两者比不是整数，14 个窗里有 9 个缺伶牙俐齿
        // （`burst-window-actions` 的唯一主项）。这里在窗开的那一格**整一对重铺一次**，
        // 把周期换成"从窗起算的 40 秒"——之后每 120 秒的三次重铺里必有一次正落在窗开。
        //
        // **判据是"三条增伤真的挂上了"，不是标称相位**（第 32 轮）：KPI 的窗由我们自己的
        // Raging/BattleVoice/RadiantFinale 三条状态定义，而它们不是同一帧落地，稳定开窗常在
        // 标称相位之后一到两秒。按标称相位钉，那一发伶牙俐齿落在窗**之前**，窗里仍然缺；
        // 改成三条都在身上才钉之后，lindwurm 的 `burst-window-actions` 直接转 PASS，
        // m2s 的 `dot-clip-per-min[stormbite]` 也从 9.30 回落到 5.11。
        //
        // 只在开场之后做（`PinPhaseAfterMs`）：开场窗里两条 DoT 才挂上几秒，重铺等于白丢 40 秒。
        var pinned = false;
        if (state.NowMs > PinPhaseAfterMs
            && low > 0
            && state.RagingRemainingMs > 0
            && state.BattleVoiceRemainingMs > 0
            && state.RadiantFinaleRemainingMs > 0)
        {
            // **窗开的那一刻 = 三条增伤里"最后落地那条"刚挂上**：三条持续时间同为 20 秒，
            // 所以最后落地的那条剩余最大；`20 秒 − 最大剩余` 就是这一窗已经开了多久。
            // 用最小剩余会算成"最先落地那条的年龄"，m1s 末窗就从 4.4 秒起算、错过 2 秒的钉死窗口。
            var newest = Math.Max(
                Math.Max(state.RagingRemainingMs, state.BattleVoiceRemainingMs),
                state.RadiantFinaleRemainingMs);
            var windowAge = DirectiveFeatures.PartyBuffDurationMs - newest;
            pinned = windowAge >= 0 && windowAge <= PinWindowAgeMs && low <= PinMaxMs;
        }

        var triggered = pinned
                        || low <= threshold
                        || (state.Song == BardSong.ArmysPaeon && low <= safetyMs);
        if (!triggered)
            return false;

        action = pinned || Math.Max(caustic, storm) <= threshold + MergeAlignMs
            ? BardAction.IronJaws
            : caustic <= storm
                ? BardAction.CausticBite
                : BardAction.Stormbite;
        return true;
    }

    /// <summary>
    /// 让伶牙俐齿"提前一格"合并两条 DoT 的容差（毫秒）。
    ///
    /// <para>
    /// 两条 DoT 在起手上相差约一个 GCD，之后各自按 45 秒转，相位差就一直保持这一个 GCD。
    /// 于是"一条到 3 秒、另一条还有 5.5 秒"是每一次续期的常态——严格按 3 秒判，就永远只能用两次
    /// 单发续期，把两条的相位差原样带下去，也永远交不出一发伶牙俐齿（KPI `burst-window-actions`
    /// 每窗都欠一发）。用伶牙俐齿顶上时，另一条被顶掉的只有这 ≤4 秒，代价是一次
    /// <see cref="BardDotRefreshGate.RefreshDeadlineMs"/> 级的裁剪，换来的是省下一格 GCD、
    /// 两条相位从此对齐。
    /// </para>
    /// <para>
    /// **取 4 秒而不是一个 GCD（2.5 秒）**（2026-11-09 实测）：宿主按 100 ms 采样，另一条读到的
    /// 剩余常是 5.6–6.0 秒，"3 秒 + 2.5 秒"刚好卡在判据外，m1s 整场只成交 2 发伶牙俐齿；
    /// 放到 4 秒之后同一场成交 6 发（烈毒 / 狂风各 8 / 7），`burst-window-actions` 15 → 12，
    /// `dot-snapshot-net` 与聚合分数一位未变，`dot-clip-per-min` 12.4 → 12.6（仍在门槛内）。
    /// 再放到 5 秒就会换出 below-mean（4 条），所以停在 4 秒。
    /// </para>
    /// <para>
    /// 这一条与旧版"两条都在 8/11/12/20 秒窗口内就对齐"不同：那些窗口一次要顶掉十几秒的存量，
    /// 实测 KPI 退化到 22–23 条；这里的容差只有一个多 GCD，顶掉的只有安全线之外的那一点点。
    /// </para>
    /// </summary>
    public const long MergeAlignMs = 4_000;

    /// <summary>相位钉死的生效时刻之后：开场窗里两条 DoT 刚挂上，重铺等于白丢 40 秒。</summary>
    public const long PinPhaseAfterMs = 60_000;

    /// <summary>
    /// 窗口开启后多久内算"窗刚开"（毫秒）。一个 GCD 多一点，容得下采样与织入延迟。
    ///
    /// <para>
    /// 判据本身要求三条增伤都真的挂上（见 <see cref="TryGetForcedRefresh"/> 的 ①d），这个窗口
    /// 只负责"刚开出来那几格"，避免把窗中段的续期也整对重铺。**2026-11-09 第 32 轮从 1.5 秒
    /// 放到 2 秒**：三条团辅不是同一帧落地，1.5 秒在多目标场景（m2s）整场一次都钉不上；
    /// 2 秒之后 lindwurm `burst-window-actions` 转 PASS、m2s `dot-clip-per-min[stormbite]`
    /// 9.30 → 5.11，回归条数不变。
    /// </para>
    /// </summary>
    public const long PinWindowAgeMs = 2_000;

    /// <summary>
    /// 窗头钉死只在"这一对快到期"时才做（毫秒）：还剩三四十秒就整对重铺，等于把那些
    /// 已经在高倍率下排队的高价值跳丢掉（`dot-snapshot-net` 的 n 越小越值钱），
    /// 还把一格重 GCD 换成了续期用的轻 GCD（`buff-covered-gcds` 掉 1）。
    /// 25 秒 = 窗长 17.8 秒 + 一个 GCD 多，正好覆盖"这一窗后半段会到期"的那一类。
    /// </summary>
    public const long PinMaxMs = 25_000;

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
