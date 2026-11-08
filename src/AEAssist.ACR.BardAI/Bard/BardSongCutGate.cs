using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 切歌门：歌**没到该切的时刻**时，换歌不进候选域。
///
/// <para>
/// <b>为什么这不是第二套策略判据。</b>与 <see cref="BardApexGate"/>、<see cref="BardDotRefreshGate"/>、
/// 窗外门同一条理由：不到点的换歌**完全合法**（玩家手按照样按得出），只是不该由规划器挑。
/// 判据因此放在候选域而不是 <see cref="BardPlanningKernel.IsLegal"/>——放进 `IsLegal` 会让内核说"非法"、
/// 世界说"合法"，世界一致性测试当场分叉。
/// </para>
///
/// <para>
/// <b>实测缺口（2026-11-05，lindwurm）。</b>歌轴完全不听周期：贤者 10.7 秒起唱、25 秒就切，
/// 放浪神只唱 15.6 秒，军神 51.3 秒起唱、唱到自然到期 96.3 秒——而贤者要到 130.7 秒才转好，
/// 于是 **34.4 秒完全没有歌**（诗心停摆、灵魂之声不再增长）。
/// 换歌的收益在搜索眼里是"立刻拿到新歌的诗心/加速"，成本是"旧歌剩下的那几跳"——
/// 而那几跳在截断视界之外，看不见。这与续期门"续一次像是白赚几跳"是同一个账面错觉。
/// </para>
///
/// <para>
/// <b>判据取三条：</b>
/// <list type="number">
/// <item><description><b>没在唱歌</b> ⇒ 放行。起唱不该被门挡住。</description></item>
/// <item><description><b>切的是周期里的下一首</b>（贤者→军神→放浪神→贤者）。跨着切（比如贤者直接跳放浪神）
/// 会让周期错位，之后每一步都排在错误的相位上。</description></item>
/// <item><description><b>当前歌剩下的时间 ≤ 这首歌该唱的余量</b>（<see cref="BardSongCycle.CutLeadMs"/>）。
/// 剩下的比该唱的还多 ⇒ 还没到点。</description></item>
/// </list>
/// 三条都过才放行进候选域。
/// </para>
///
/// <para>
/// <b>读不到量谱时放行。</b>与绝峰门同一条：离线夹具、教师、内核测试未必填
/// <see cref="PlanGaugeField.SongRemainingMs"/>，"缺失"不能被当成"还剩 0 毫秒"——
/// 那会把换歌从所有离线路径上剪掉。
/// </para>
/// </summary>
public static class BardSongCutGate
{
    /// <summary>这一发要不要进候选域。</summary>
    /// <param name="state">规划状态。</param>
    /// <param name="spec">候选动作的规格。</param>
    public static bool ShouldOffer(in PlannerState state, in BardActionSpec spec)
    {
        // 不是换歌动作 ⇒ 这门不管它。
        if (!BardSongCycle.TryTargetSong(in spec, out var target))
            return true;

        // 读不到量谱 ⇒ 不判（见类型注释最后一段）。
        if (!state.TryGetGauge(PlanGaugeField.SongRemainingMs, out var remainingMs))
            return true;

        var current = BardMechanics.SongOf(in state);

        // ① 没在唱歌：起唱放行。
        if (current == BardMechanics.SongMagesBallad
            || current == BardMechanics.SongArmysPaeon
            || current == BardMechanics.SongWanderersMinuet)
        {
            // ② 只能切周期里的下一首。
            if ((int)target != (int)BardSongCycle.Next((BardSong)current))
                return false;

            // ③ 还没到该切的时刻（余量按**这个副本的爆发周期**算：130 秒周期 ⇒ 军神 44 秒，见 `BardSongCycle.LayoutFor`）。
            //    周期切点是固定时间轴，不是可学习的战术判断，所以保留（用户 2026-11-08 选定的硬门，见 BardSongScheduleTests）。
            var cutLead = BardSongCycle.CutLeadMs((BardSong)current, state.BurstCycleMs);
            if (remainingMs > cutLead)
                return false;
        }

        return true;
    }
}
