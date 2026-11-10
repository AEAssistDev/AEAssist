using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 切歌门：歌**没到该切的时刻**时，换歌不进候选域。
///
/// <para>
/// <b>为什么这不是第二套策略判据。</b>与 <see cref="BardDotRefreshGate"/>、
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
/// <b>判据取两条</b>（2026-11-09 §7 Step 3：删掉"必须切周期下一首"）：
/// <list type="number">
/// <item><description><b>没在唱歌</b> ⇒ 放行。起唱不该被门挡住。</description></item>
/// <item><description><b>当前歌剩下的时间 ≤ 这首歌该唱的余量</b>（<see cref="BardSongCycle.CutLeadMs"/>）。
/// 剩下的比该唱的还多 ⇒ 还没到点。</description></item>
/// </list>
/// <b>切哪一首不再由门回答</b>：三首歌各有自己的 Fire 位（§7 Step 2），L1 的
/// <see cref="Valuation.BardSongValue.Delta"/> 给它们标价，位与收益一起决定。门只保留
/// "现在能不能换"这一件**算术上的合法性**。
/// </para>
///
/// <para>
/// <b>为什么第二条（③）先留着，而不是交给 SongValue。</b>歌 45 秒、复唱 120 秒，三首在
/// 35 秒内烧完就会有 80 秒以上无歌——这个代价是**一次换歌的全局机会成本**，不是"这一发
/// 换不换"的即时收益。`SongValue.Delta` 只比较"旧歌剩余几跳 vs 新歌满 14 跳"，那个差值
/// 恒为正（换掉 30 秒的贤者去唱放浪神，账面 +800），于是 L1 会在 3 秒内把三首全按掉。
/// 要删③，得先让歌价值把"这首的复唱被提前消耗"算进去；在那之前留一条时间规则是**估值
/// 缺口的护栏**，不是策略偏好（同类：DoT 续期门的 3 秒线）。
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
    /// <summary>
    /// 切点提前量（毫秒）：歌进入"该切了"的那一小段时，允许它在 GCD 织入窗里提前落一发。
    ///
    /// <para>
    /// 歌是 oGCD，只能借 GCD 周期的织入槽落地；而宿主的 oGCD 车道在"GCD 已就绪、正等下一发 GCD"
    /// 那一段是关着的（起手契约要求如此）。切点若正好落在这一段，这一发就会推到歌过期之后，
    /// 整首白丢——m2s 的军神 `idle-aligned` 2.05（参考 0.92）就是这么来的：复唱早已转好，
    /// 却因为切点撞在"GCD 就绪"的缝里一次也切不出去。
    /// 让切点提前一点进候选域，等于把这一发挪到上一个 GCD 的织入窗里。
    /// </para>
    /// <para>
    /// <b>为什么是 800 而不是一个 GCD（2 500）。</b>提前量直接吃进歌的实际时长：2 500 让切点
    /// 提前了 2.2 秒，实测放浪神/贤者只唱 40.8 / 41.9 秒（`LayoutFor` 排的是 43 / 43 / 34），
    /// 与 2026-11-09 交接文档 §3.6 记的"切歌早 2–2.5 秒"是同一件事。逐值扫（三场
    /// `eval --suite=reference`，lindwurm 歌段长度取自 trace）：
    /// <c>2 500 → 40.8/41.9/37.4、aggregate 23 432.86</c>；
    /// <c>1 500 → 41.9、23 511.50</c>；<c>1 000 → 42.0、23 613.96</c>；
    /// <c>800 → 43.3/42.2/34.8、23 662.07</c>；<c>700 → 43.3/42.3/34.7、23 681.63</c>；
    /// <c>500 → 42.5、23 601.54</c>；<c>350 → 23 314.81</c>；<c>0 → 54.7（歌过期才重唱）、23 391.05</c>。
    /// 700–1 000 是一个平台（差 &lt; 0.3 %，在 GCD 粒度噪声内），0 与 350 会掉回"切点撞进关着的车道"。
    /// 取 800：比 700 更居中，且三首歌的实际时长与 `LayoutFor` 的 43/43/34 对得上。
    /// </para>
    /// </summary>
    public const long WeaveLeadMs = 800;

    /// <summary>这一发要不要进候选域。</summary>
    /// <param name="state">规划状态。</param>
    /// <param name="spec">候选动作的规格。</param>
    public static bool ShouldOffer(in PlannerState state, in BardActionSpec spec)
    {
        // 不是换歌动作 ⇒ 这门不管它。
        if (!BardSongCycle.TryTargetSong(in spec, out _))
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
            // ② 还没到该切的时刻（余量按**这个副本的爆发周期**算：130 秒周期 ⇒ 军神 44 秒，见 `BardSongCycle.LayoutFor`）。
            //    §7 Step 3 只删掉了"必须切周期下一首"；这一条是"别把还在跳的歌扔掉"的护栏，
            //    理由见类型注释：`SongValue` 还算不出复唱被提前消耗的代价。
            var cutLead = BardSongCycle.CutLeadMs((BardSong)current, state.BurstCycleMs);
            if (remainingMs > cutLead + WeaveLeadMs)
                return false;
        }

        // ③ 顺序偏好：候选不是周期该唱的那一首、而那一首更好且现在换得过去 ⇒ 这一发让位。
        //    歌的复唱 120 秒本来就把顺序钉在 放浪神 → 贤者 → 军神 上，这条只是把"顺序"由
        //    `BardSongModel` 显式回答（而不是靠复唱时间偶然正确）；判据与数值见
        //    `BardSongModel.PrefersAnotherSong`，弱偏好，不替代前两条。
        if (BardSongCycle.TryTargetSong(in spec, out var song) && BardSongModel.PrefersAnotherSong(in state, (int)song))
            return false;

        return true;
    }
}
