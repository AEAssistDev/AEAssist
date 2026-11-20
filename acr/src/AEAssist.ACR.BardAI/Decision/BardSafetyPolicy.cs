using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>DoT 续期安全层：按设置的安全冗余强制补 DoT，不让 L1 的收益投票覆盖。</summary>
public static class BardSafetyPolicy
{
    /// <summary>伶牙俐齿安全冗余的默认值（毫秒）。</summary>
    public const long DefaultIronJawsSafetyMs = 2_000;

    /// <summary>让两条 DoT 合并续期时，较短那条允许提前的容差（毫秒）。</summary>
    public const long MergeAlignMs = 4_000;

    /// <summary>相位钉死的生效时刻之后：开场窗里两条 DoT 刚挂上，重铺等于白丢 40 秒。</summary>
    public const long PinPhaseAfterMs = 60_000;

    /// <summary>窗口开启后多久内算"窗刚开"（毫秒）。</summary>
    public const long PinWindowAgeMs = 2_000;

    /// <summary>窗头钉死只在"这一对快到期"时才做（毫秒）。</summary>
    public const long PinMaxMs = 25_000;

    /// <summary>相位差超过两个合并带即视为病态错相：单补较短那条只会把差在 d 与一条存续期减 d 之间来回推。</summary>
    public const long RealignPhaseGapMs = 2 * MergeAlignMs;

    /// <summary>整对重铺只允许顶掉半条以内的存量，避免把接近满存的另一条整段作废。</summary>
    public const long RealignMaxStockMs = BardDotValuation.DotDurationMs / 2;

    /// <summary>设置秒数 → 安全冗余毫秒：夹到 0–5 秒再四舍五入，非有限值与非正数按 0。</summary>
    public static long ClampSafetyMs(double seconds) =>
        double.IsFinite(seconds) && seconds > 0d
            ? (long)Math.Round(Math.Clamp(seconds, 0d, 5d) * 1000d)
            : 0L;

    /// <summary>
    /// 在候选域里找安全层要的那一发；-1 = 域里没有它。
    ///
    /// <para>
    /// 判据（<see cref="TryGetForcedRefresh"/>）与"在域里挑出它"是两步：这一步只做查找，
    /// 所以"域里放行了、这里又判成不需要"这种半套不可能出现——两个宿主（生产 resolver 与场景宿主）
    /// 都只调这一个查找，不各写一份循环。
    /// </para>
    /// </summary>
    /// <param name="candidates">当帧的候选域。</param>
    /// <param name="action">安全层判出的强制动作。</param>
    public static int IndexOf(ReadOnlySpan<GreedyCandidate> candidates, BardAction action)
    {
        for (var index = 0; index < candidates.Length; index++)
        {
            if (candidates[index].Catalog == action)
                return index;
        }

        return -1;
    }

    /// <summary>这一拍强制用哪个动作续期；false 表示不强制。</summary>
    public static bool TryGetForcedRefresh(in BardState state, long safetyMs, out BardAction action)
    {
        action = BardAction.IronJaws;
        if (safetyMs <= 0 || state.CausticRemainingMs <= 0 || state.StormRemainingMs <= 0)
            return false;

        if (state.InFinalBurst)
            return false;

        var caustic = state.CausticRemainingMs;
        var storm = state.StormRemainingMs;
        var low = Math.Min(caustic, storm);
        var threshold = Math.Max(safetyMs, BardDotRefreshGate.RefreshDeadlineMs);

        // 窗**尾**把续期相位钉进窗里：三条增伤都还挂着（说明窗没关）且只差一个 GCD 槽就关窗时刷新，
        // 让这一条 45 秒的受祝福部分尽量延伸到增伤结束之后。窗开时刷只是把窗本身覆盖掉，
        // 覆盖完就到期，等于把一次刷新花在本来就有增伤的时间上。
        //
        // **实测（2026-11-20）：这条分支在三条开发轴上从不触发**——外层判据命中 17 489 次、
        // 真正钉住 0 次。原因是 DoT 走 42 秒节拍、与增伤窗不同相，等到三条增伤只剩 2 秒时
        // DoT 的剩余总长于 `PinMaxMs`（25 秒）。所以真正带来收益的是"不再在窗开时抢这一格"，
        // 而"窗尾钉住"目前只是护栏。要真的把 DoT 周期搬到窗上，得靠一次有意的相位搬移
        // （付一格续期换后续 2–3 个周期落在窗上），那是多步估价的事，不是这条判据能做的。
        var pinned = false;
        if (state.NowMs > PinPhaseAfterMs
            && low > 0
            && state.RagingRemainingMs > 0
            && state.BattleVoiceRemainingMs > 0
            && state.RadiantFinaleRemainingMs > 0)
        {
            var newest = Math.Max(
                Math.Max(state.RagingRemainingMs, state.BattleVoiceRemainingMs),
                state.RadiantFinaleRemainingMs);
            pinned = newest <= PinWindowAgeMs && low <= PinMaxMs;
        }

        var triggered = pinned
                        || low <= threshold
                        || (state.Song == BardSong.ArmysPaeon && low <= safetyMs);
        if (!triggered)
            return false;

        var longer = Math.Max(caustic, storm);
        // 病态错相：两条被开场形状错开到一整条存续期之外时，单补较短那条只会让相位差在
        // d 与「一条存续期 − d」之间永久震荡，两个值都进不了合并窗，整场交不出伶牙俐齿。
        // 较长那条还没攒到半条存量时，这一拍整对重铺一次把相位并回来：顶掉的是那半条
        // 以内的存量，换来后续同相、可由窗口钉死、不再需要每条各补一次。
        var realign = longer - low > RealignPhaseGapMs && longer <= RealignMaxStockMs;
        action = pinned || longer <= threshold + MergeAlignMs || realign
            ? BardAction.IronJaws
            : caustic <= storm
                ? BardAction.CausticBite
                : BardAction.Stormbite;
        return true;
    }
}
