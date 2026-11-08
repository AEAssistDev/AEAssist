using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 碎心箭的留存门：**军神期间没满层就先攒着**，等到下一轮放浪神爆发窗再打。
///
/// <para>
/// <b>用户原话（2026-11-05）。</b>"如果歌曲顺序是放浪神→贤者→军神，通常军神期间会留一些碎心箭，
/// 方便切换到下一轮放浪神爆发期时，把这些碎心箭打进爆发。"
/// </para>
///
/// <para>
/// <b>为什么这不与 <see cref="BardBurstWindow"/> 重复。</b>爆发窗只压"自身增伤开关"这类
/// 零威力能力技（<see cref="BardBurstSwitches"/>），碎心箭是有伤害的 oGCD（威力 180），
/// 没有这道门时它在窗外照打——实测军神期每 15 秒交一发，切到放浪神时手上基本是空的。
/// 这一门补的正是"有伤害、但打进窗更值"的中间地带。
/// </para>
///
/// <para>
/// <b>为什么必须留一点、不能全留。</b>复唱是充能制（3 层、15 秒一层），层满之后复唱不再走，
/// 于是"攒着"会变成"少打"。所以：<b>满层就交</b>——除非下一窗口比一层复唱还近，
/// 那时攒着能多打一发窗内。未满层才攒，且只在窗口落得进视界内时攒：窗口远得超出
/// 规划视界，攒下的价值没人会兑现，等于白白推迟复唱。
/// </para>
///
/// <para>
/// <b>只认共享复唱组，不认 id。</b>碎心箭（36975）与死亡箭雨（117）共用同一组充能
/// （事实表 <c>RecastGroup 9</c>），攒的是同一份资源，所以判据挂在组上。
/// 组号从事实表按 catalog 键认出，数据版本换 id 时跟着走。
/// </para>
///
/// <para>
/// <b>读不到量谱或复唱槽时放行。</b>与其余各门同一条：离线夹具、教师未必填这些观测，
/// "缺失"不能被当成"满了"或"空了"。
/// </para>
/// </summary>
public static class BardHeartbreakGate
{
    /// <summary>规划视界：窗口比这更远时不为它压着复唱。与生产视界同量级。</summary>
    private const long HoldHorizonMs = 37_500;

    /// <summary>只在窗口前的这一段里攒：更早交出去的那几发换不出多少窗内价值，白白推迟复唱。</summary>
    private const long HoldSinceMs = 20_000;

    /// <summary>碎心箭所在的共享复唱组键；事实表里没有这个动作时为 <see cref="int.MinValue"/>（门永远放行）。</summary>
    private static readonly int SharedGroupKey = ResolveSharedGroupKey();

    /// <summary>这一发要不要进候选域。</summary>
    /// <param name="state">规划状态。</param>
    /// <param name="spec">候选动作的规格。</param>
    public static bool ShouldOffer(in PlannerState state, in BardActionSpec spec)
    {
        if (SharedGroupKey == int.MinValue)
            return true;

        // 不是那一组充能（碎心箭 / 死亡箭雨）⇒ 这门不管它。
        if (BardActionTable.GroupKeyOf(in spec) != SharedGroupKey)
            return true;

        // 只在军神期留：其余歌的窗口关系不同（放浪神自己就是窗口，贤者在窗口之后）。
        var song = (BardSong)BardMechanics.SongOf(in state);
        if (song != BardSong.ArmysPaeon)
            return true;

        // 窗已经开了：现在是兑现的时候，不是攒的时候。
        if (state.InBurstWindow)
            return true;

        if (!state.TryGetGauge(PlanGaugeField.SongRemainingMs, out var songRemainingMs))
            return true;

        var index = state.IndexOfRecastGroup(SharedGroupKey);
        if (index < 0)
            return true;

        var slot = state.RecastGroups[index];
        if (!slot.HasCharge(state.NowMs))
            return true;

        var elapsed = BardSongCycle.SongDurationMs - songRemainingMs;
        if (!BardSongCycle.TryMsUntilNextWanderers(song, elapsed, state.BurstCycleMs, out var toWindow))
            return true;

        // 窗口远出视界：攒下来也没人兑现，不如现在就打，让复唱继续走。
        if (toWindow > HoldHorizonMs)
            return true;

        // 还没进"该攒"的那一段：现在交，复唱还能在窗口前转回来。
        if (toWindow > HoldSinceMs)
            return true;

        // 满层：复唱已经停了，再攒就是白丢。除非窗口比一层复唱还近——那时攒着能多打一发窗内。
        if (slot.Charges >= slot.MaxCharges && toWindow > slot.PerChargeMs)
            return true;

        // 其余情况（未满层，或满层但窗口就在一层复唱之内）：留着，等窗口。
        return false;
    }

    /// <summary>从事实表认出碎心箭所在的复唱组键；认不出返回 <see cref="int.MinValue"/>。</summary>
    private static int ResolveSharedGroupKey()
    {
        foreach (var action in BardActionTable.Actions)
        {
            if (!string.Equals(action.Key, "heartbreak-shot", StringComparison.Ordinal))
                continue;

            return BardActionTable.GroupKeyOf(action);
        }

        return int.MinValue;
    }
}
