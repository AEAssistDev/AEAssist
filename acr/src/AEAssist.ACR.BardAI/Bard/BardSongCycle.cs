using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 歌轴的**周期算术**：三首歌唱多长、什么时候切下一首、下一首是哪首。
///
/// <para>
/// <b>为什么这段数学必须在内核里。</b>歌是候选域里的一等动作，什么时候允许切是**域**层面的问题，
/// 只能在 <see cref="BardPlanningKernel.CandidateActions"/> 里判；而内核看不见包层的
/// <see cref="CutLeadMs"/>。两份各写一遍（43 / 34 的字面量在两处出现）就是"两个真相"——
/// 所以这里成为唯一实现，包层转调用本类型。
/// </para>
///
/// <para>
/// <b>为什么歌不该唱满 45 秒。</b>三首歌各自的复唱都是 120 秒（事实表 <c>RecastMs=120000</c>），
/// 而三首歌自然时长合计 135 秒 &gt; 120 秒。要把"每首歌每 120 秒重唱一次"这件事排成一条不留空档的轴，
/// 三段的长度就必须合计**不超过** 120 秒 + 余量，于是只能切短：余量 0 时是 <c>43 / 43 / 34</c>，
/// 出厂余量 <see cref="DefaultCycleSlackMs"/> 时是 <c>43 / 43 / 35.5</c>。
/// 唱满 45 秒的后果不是"多唱了两秒"，而是**下一首歌的复唱还没转好**，
/// 于是从当前歌自然到期到下一首可唱之间出现一段无歌空档：诗心判定停摆、
/// 军神加速消失、灵魂之声不再增长。
/// </para>
///
/// <para>
/// <b>为什么是 43 / 43 / 余下而不是别的分法。</b>贤者的期望威力高于军神（贤者每次诗心给碎心箭一族
/// 减 7.5 秒复唱，军神给的是 4%/层的加速），所以多给贤者、少给军神。唯一的经验值是两首团辅歌
/// 各自让出的 2 秒（<see cref="LeadMs"/>）：它们必须在团辅窗之前重唱。军神段由周期剩多少推出来，
/// 从来不是手写的 34 或 35.5。
/// </para>
///
/// <para>
/// <b>周期不是永远 120 秒。</b>120 秒只是"三首歌复唱都是 120 秒"时的巧合。真正的锚点是**爆发窗**：
/// 副本第二轮爆发在 130 秒，歌轴就该排成 43-43-44；在 140 秒就是 45-45-45 再空 5 秒。
/// 周期由 <see cref="LayoutFor"/> 消费：时间轴声明了 `Allowed` 爆发时段时，
/// 由 <see cref="TryCycleFromBurstWindows"/> 从相邻两个起点算出来；没有时间轴才退回
/// <see cref="CycleMs"/>。**歌的顺序与时长都是版本先验**（见 <see cref="Next"/> 的注释），
/// 换版本要按新的歌价值表重算，不能照抄这三个数字。
/// </para>
///
/// <para>
/// <b>余量（<see cref="DefaultCycleSlackMs"/>）与爆发网格是两件事。</b>歌轴周期 =
/// 爆发周期 + 余量；爆发网格仍然是**队伍支援窗**的 120 秒（<c>BardScheduler.PartyBuffCycleMs</c>），
/// 两者混用会让四件团辅每圈往外漂。见 <see cref="LayoutFor"/> 的推导。
/// </para>
/// </summary>
public static class BardSongCycle
{
    private static readonly GeneratedGauge Facts = GeneratedFacts.Gauge;

    /// <summary>一首歌的自然时长（毫秒）。</summary>
    public const long SongDurationMs = GeneratedFacts.SongDurationMs;

    /// <summary>一个完整歌 + 爆发周期的长度（毫秒）：放浪神复唱 120 秒。</summary>
    public const long CycleMs = GeneratedFacts.SongCycleMs;

    /// <summary>
    /// 两首团辅歌的提前量（毫秒）：它们各自要在团辅窗之前重唱，所以固定让出 2 秒——**唯一的**经验值；
    /// 军神段由周期剩多少推出来，不手写。
    /// </summary>
    public const long LeadMs = 2_000;

    /// <summary>军神段的保底下限（毫秒）：算出来比它还短说明周期常量配错了，回退到 43/43/34。</summary>
    public const long MinArmysMs = 20_000;

    /// <summary>
    /// 从时间轴接受的最小/最大爆发周期（毫秒）：超出这个范围的"间隔"多半是漏了一条爆发窗，
    /// 拿来排歌轴会让三首歌排成一条错位的时间轴，所以宁可退回复唱周期。
    /// </summary>
    public const long MinBurstCycleMs = 90_000;

    /// <summary>见 <see cref="MinBurstCycleMs"/>。</summary>
    public const long MaxBurstCycleMs = 200_000;

    /// <summary>
    /// 歌轴每个周期的**显式余量**（毫秒）：出厂 1 500，允许 <see cref="MinCycleSlackMs"/>..<see cref="MaxCycleSlackMs"/>。
    ///
    /// <para>
    /// <b>推导（余量从哪来、为什么必须是显式的一个数）。</b>设歌轴周期 = <see cref="CycleMs"/> + slack。
    /// 第 i 首在 <c>o_i</c> 起唱，它下一次轮回到自己是 <c>o_i + 周期</c>；而它自己的复唱在
    /// <c>o_i + 120 秒</c> 就绪（三首复唱都是 120 秒）。于是"复唱就绪 → 真正切进去"的余量
    /// 恒等于 <c>周期 − 120 秒 = slack</c>，三首歌一样多，与三段怎么分无关。
    /// 余量 0（旧的 43/43/34）时两者**结构性重合**：任何一次 +600 毫秒的位移都会把切点推到复唱
    /// 就绪之前——完美音调让位正是这种位移（<c>AnimationLockMs = 600</c>，宿主在动画锁期间关掉 oGCD
    /// 车道，于是切歌只能等下一个 GCD），代价是 `no charge left in the recast group` 干脆拒掉这一刀、
    /// 整条歌轴停 `SongCutRetryMs`。
    /// </para>
    /// <para>
    /// <b>为什么是 1 500 而不是 2 500。</b>余量拿"歌时间"去换：余量全落在军神段，slack 越大，
    /// 军神末段→放浪神的切点越晚。`eval` 扫描（selection / phase 聚合）：0 → 25 462.24 / 28 801.73；
    /// 600 → 25 462.24 / 28 787.93；1 000 → 25 462.24 / 28 366.86；**1 500 → 25 603.05 / 28 596.53**；
    /// 2 000 → 25 510.54 / 28 552.61；2 500 → 25 433.27 / 28 552.61。1 500 是唯一"selection 峰值 +
    /// lindwurm 27 667 → 28 278 + 自由场不跌"的档；再大只换来 phase 更大的退化。
    /// 它同时是让位记账的预算上界（一圈三首歌各让一次 = 1 800 毫秒 &gt; 1 500，所以第三刀必须拒），
    /// 见 <c>BardScheduler.CanDeferSongCut</c>。
    /// </para>
    /// <para>
    /// 所以它是一个**排班数据**（跟着 <see cref="CutDurationMs"/> / <see cref="CutLeadMs"/> 的参数走），
    /// 不是把 34 改成 36 的魔法数：改了它，三段长度、切点提前量与
    /// <c>SchedulePlan.Default</c> 的歌轴一起变，`ScheduleFingerprint` 里的 `song &lt;id&gt; &lt;lead&gt;`
    /// 行也跟着变（出厂值：军神 11 000 → 9 500）。
    /// </para>
    /// </summary>
    public const long DefaultCycleSlackMs = 1_500;

    /// <summary>允许的最小余量（毫秒）：0 = 旧行为（三段合计正好 120 秒，切点与复唱就绪重合）。</summary>
    public const long MinCycleSlackMs = 0;

    /// <summary>
    /// 允许的最大余量（毫秒）：再大就要么把军神拉到接近满 45 秒、要么每圈留下空窗，
    /// 两条都是"为了余量丢掉歌时间"，换不来收益。
    /// </summary>
    public const long MaxCycleSlackMs = 5_000;

    /// <summary>放浪神段长度：歌自然时长减去团辅歌的提前量（45 − 2 = 43 秒）。</summary>
    public static long WanderersCutMs => SongDurationMs - LeadMs;

    /// <summary>贤者段长度：与放浪神同为团辅歌，同样让出 2 秒（43 秒）。</summary>
    public static long MagesCutMs => SongDurationMs - LeadMs;

    /// <summary>
    /// 一个周期里三首各唱多久。周期 = 爆发周期 + <see cref="SlackMs"/>：歌轴跟着爆发窗排，
    /// 但每圈多买 <see cref="SlackMs"/> 的余量（见 <see cref="DefaultCycleSlackMs"/> 的推导）。
    ///
    /// <para>
    /// **为什么可以超过 120 秒。**三首歌各自复唱 120 秒，但"这首歌下一次重唱"要等的是
    /// **同一个周期回到它**（第 130 秒的放浪神），不是 120 秒那一刻。所以只要每首不超过自然时长 45 秒，
    /// 周期拉长到 135 秒以内都能排满；超过 135 秒的部分只能留空窗。
    /// </para>
    /// </summary>
    /// <param name="WanderersMs">放浪神段长度。</param>
    /// <param name="MagesMs">贤者段长度。</param>
    /// <param name="ArmysMs">军神段长度。</param>
    /// <param name="CycleMs">这一圈**爆发周期**（两个爆发窗起点的间隔），不含余量。</param>
    /// <param name="SlackMs">这一圈买到的余量（<see cref="RecastMarginMs"/> 就是它）。</param>
    public readonly record struct Layout(long WanderersMs, long MagesMs, long ArmysMs, long CycleMs, long SlackMs = 0)
    {
        /// <summary>歌轴一圈的实际长度（周期 + 余量）。</summary>
        public long PeriodMs => CycleMs + SlackMs;

        /// <summary>三首歌合计时长。</summary>
        public long TotalMs => WanderersMs + MagesMs + ArmysMs;

        /// <summary>排满之后剩下的无歌空窗（0 = 刚好接上；周期 + 余量 &gt; 135 秒时才有）。</summary>
        public long GapMs => Math.Max(0, PeriodMs - TotalMs);

        /// <summary>
        /// 每首歌"复唱就绪 → 下一次切进去"的余量（毫秒）：<c>周期 + 余量 − 复唱周期 = SlackMs</c>。
        /// 三首歌同一个数（复唱都是 120 秒，轮回到它的间隔也是同一个周期），所以这里只给一个值。
        /// </summary>
        public long RecastMarginMs => PeriodMs - CycleMs;

        /// <summary>这首歌该唱多久；无歌返回 0。</summary>
        public long DurationOf(BardSong song) => song switch
        {
            BardSong.WanderersMinuet => WanderersMs,
            BardSong.MagesBallad => MagesMs,
            BardSong.ArmysPaeon => ArmysMs,
            _ => 0,
        };

        /// <summary>这首歌的提前量（自然时长 − 该唱时长）；无歌返回 0。</summary>
        public long LeadOf(BardSong song) => song == BardSong.None ? 0 : SongDurationMs - DurationOf(song);
    }

    /// <summary>
    /// 按周期排出三首各唱多久。
    ///
    /// <para>
    /// 起点是"两首团辅歌各让出 2 秒"（<see cref="LeadMs"/>，唯一的经验值），军神段吃掉剩余：
    /// 120 秒周期 + 0 余量 ⇒ 43/43/34；+ 2 500 余量 ⇒ 43/43/36.5（合计 122.5 秒）。
    /// 军神段放不下时（周期 + 余量 &gt; 129 秒），先把两首团辅歌往 45 秒拉（各还有 2 秒余量、余数给贤者），
    /// 三首都满还有剩就留空窗；周期太短（&lt; 106 秒）则把两首团辅歌压短给军神保底。
    /// </para>
    /// <para>
    /// <b>余量的落点。</b>余量只加在军神段（前两段固定 43 秒）：军神段本来就是"周期剩多少唱多少"的
    /// 那一段，把余量放这里不改变两首团辅歌与团辅窗的对齐，也不改变它们的切点；
    /// 别把它摊到三段上——那会把两首团辅歌的切点往后推，撞上团辅窗。
    /// </para>
    /// </summary>
    /// <param name="cycleMs">两个爆发窗起点的间隔；0/负数按 <see cref="CycleMs"/>（120 秒）处理。</param>
    /// <param name="slackMs">本圈余量（毫秒，夹在 <see cref="MinCycleSlackMs"/>..<see cref="MaxCycleSlackMs"/>；0 = 旧行为）。</param>
    public static Layout LayoutFor(long cycleMs, long slackMs = 0)
    {
        var slack = Math.Clamp(slackMs, MinCycleSlackMs, MaxCycleSlackMs);
        var cycle = (cycleMs > 0 ? cycleMs : CycleMs) + slack;
        var wanderers = WanderersCutMs;
        var mages = MagesCutMs;
        var armys = cycle - wanderers - mages;

        if (armys > SongDurationMs)
        {
            // 军神最多 45 秒，多出来的时间补给两首团辅歌；都到 45 还有剩就是空窗。
            var room = (SongDurationMs - wanderers) + (SongDurationMs - mages);
            var stretch = Math.Min(armys - SongDurationMs, room);
            var each = stretch / 2;
            wanderers += each;
            mages += each + (stretch % 2);
            armys = Math.Min(SongDurationMs, cycle - wanderers - mages);
        }
        else if (armys < MinArmysMs)
        {
            // 周期太短：两首团辅歌等比压短，给军神留够保底；仍不够就按保底截断（宁可空窗也不倒挂）。
            var each = Math.Clamp((cycle - MinArmysMs) / 2, MinArmysMs, SongDurationMs - LeadMs);
            wanderers = each;
            mages = each;
            armys = Math.Clamp(cycle - wanderers - mages, MinArmysMs, SongDurationMs);
        }

        // `CycleMs` 存**爆发周期**（不含余量）而余量单独存：两者混成一个数之后，
        // "爆发网格跟着 120 秒走、歌轴跟着 122.5 秒走"这件事就没法在类型上表达。
        return new Layout(wanderers, mages, armys, cycleMs > 0 ? cycleMs : CycleMs, slack);
    }

    /// <summary>这首歌在轴上应该唱多久（毫秒）；无歌返回 0。</summary>
    /// <param name="song">歌（量谱枚举值）。</param>
    /// <param name="cycleMs">爆发周期；0 = 不知道，按 120 秒。</param>
    /// <param name="slackMs">本圈余量（见 <see cref="DefaultCycleSlackMs"/>）；0 = 旧行为。</param>
    public static long CutDurationMs(BardSong song, long cycleMs = 0, long slackMs = 0) =>
        LayoutFor(cycleMs, slackMs).DurationOf(song);

    /// <summary>
    /// 离自然到期还有多久就开始切：提前量 = 歌自然时长 − 切歌时长。120 秒周期、0 余量下
    /// 放浪神/贤者 2 秒（43 秒切）、军神 11 秒（34 秒切）；出厂余量 2 500 时军神只提前 8.5 秒
    /// （36.5 秒切）；周期变长时提前量跟着变小（45 秒切 = 0）。
    /// </summary>
    /// <param name="song">歌（量谱枚举值）；无歌返回 0。</param>
    /// <param name="cycleMs">爆发周期；0 = 不知道，按 120 秒。</param>
    /// <param name="slackMs">本圈余量（见 <see cref="DefaultCycleSlackMs"/>）；0 = 旧行为。</param>
    public static long CutLeadMs(BardSong song, long cycleMs = 0, long slackMs = 0) =>
        LayoutFor(cycleMs, slackMs).LeadOf(song);

    /// <summary>
    /// 周期里的下一首：放浪神 → 贤者 → 军神 → 放浪神。
    ///
    /// <para>
    /// **这条顺序是先验知识，不是永恒事实**。它成立是因为当前版本里
    /// 放浪神给的是爆发窗本身、贤者的诗心换碎心箭减复唱、军神只给每层 4% 加速——
    /// 于是"先让两首团辅歌覆盖团辅窗，再用军神吃掉周期尾巴"。哪天版本改了歌的效果
    /// （诗心产出、加速、复唱时长），**顺序与三段时长都要重新算**，
    /// 不能照着这里的 43/43/34 抄。判据在 `GeneratedFacts` 与 `BardDpsModel` 的歌价值表里。
    /// </para>
    /// </summary>
    /// <param name="song">当前歌；无歌（<see cref="BardSong.None"/>）时给出周期的起点（放浪神）。</param>
    public static BardSong Next(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => BardSong.MagesBallad,
        BardSong.MagesBallad => BardSong.ArmysPaeon,
        _ => BardSong.WanderersMinuet,
    };

    /// <summary>
    /// 从时间轴的爆发时段推"两个爆发窗起点之间的间隔"；推不出来返回 <c>false</c>。
    ///
    /// <para>
    /// 只认 <see cref="TimelineBurstMode.Allowed"/>：`Forbidden` 段是"不许开"，它的起点不是爆发点。
    /// 取"最近一个已经开始的"与"下一个还没开始的"两条起点相减——像"爆发在 130 秒才进
    /// ⇒ 周期 130 秒 ⇒ 43-43-44"那种副本。缺任意一头就不编：木桩与离线路径
    /// 退回 120 秒的复唱周期。
    /// </para>
    /// </summary>
    /// <param name="windows">时间轴上的爆发时段。</param>
    /// <param name="nowMs">时间轴时基下的当前时刻。</param>
    /// <param name="cycleMs">输出：周期（毫秒），落在 <see cref="MinBurstCycleMs"/>..<see cref="MaxBurstCycleMs"/> 内才有效。</param>
    public static bool TryCycleFromBurstWindows(
        IReadOnlyList<TimelineBurstWindow> windows,
        long nowMs,
        out long cycleMs)
    {
        cycleMs = 0;
        if (windows.Count == 0)
            return false;

        var lastStart = long.MinValue;
        var nextStart = long.MaxValue;
        for (var index = 0; index < windows.Count; index++)
        {
            var window = windows[index];
            if (window.Mode != TimelineBurstMode.Allowed)
                continue;

            if (window.StartMs <= nowMs)
            {
                if (window.StartMs > lastStart)
                    lastStart = window.StartMs;
            }
            else if (window.StartMs < nextStart)
            {
                nextStart = window.StartMs;
            }
        }

        if (lastStart == long.MinValue || nextStart == long.MaxValue)
            return false;

        var cycle = nextStart - lastStart;
        if (cycle is < MinBurstCycleMs or > MaxBurstCycleMs)
            return false;

        cycleMs = cycle;
        return true;
    }

    /// <summary>
    /// 距**下一个诗心判定边界**还有多久（毫秒）：歌自己的 3 秒计时器，边界是 3、6、…，
    /// 严格早于歌时长（45 秒的歌有 14 个边界，45.0 秒那次不判——那是到期，不是判定）。
    ///
    /// <para>
    /// 与 <see cref="BardMechanics"/> 推进时用的是同一条边界公式：歌的进度由"剩余"反推，
    /// 不另存一份。返回 <see cref="long.MaxValue"/> 表示这首歌剩下的时间里再没有边界——
    /// 调用方据此判断"再等等也攒不到"，而不是把一个假数当"马上就到"。
    /// </para>
    /// </summary>
    /// <param name="songRemainingMs">当前歌还剩多久（毫秒）。</param>
    public static long MsToNextProcTick(long songRemainingMs)
    {
        var interval = Facts.SongProcIntervalMs;
        if (interval <= 0 || songRemainingMs <= 0)
            return long.MaxValue;

        var elapsed = SongDurationMs - songRemainingMs;
        if (elapsed < 0)
            elapsed = 0;

        var boundary = ((elapsed / interval) + 1) * interval;
        return boundary < SongDurationMs ? boundary - elapsed : long.MaxValue;
    }

    /// <summary>
    /// 这一发是不是"唱某首歌"，是的话输出它会把 <see cref="PlanGaugeField.ActiveSong"/> 设成什么。
    ///
    /// <para>
    /// 判据取自事实表的形状（<c>GaugeEffects</c> 里有 <c>set / active-song</c>），不写死
    /// 114 / 116 / 3559 三个 id——数据版本换歌的 id 时这里跟着走。这与
    /// <see cref="BardBurstSwitches"/> 从 <c>AppliedStatuses</c> 的形状推开关是同一个做法。
    /// </para>
    /// </summary>
    /// <param name="spec">候选动作的规格。</param>
    /// <param name="song">输出：目标歌（<see cref="BardSong"/> 的量谱枚举值）。</param>
    public static bool TryTargetSong(in BardActionSpec spec, out BardSong song)
    {
        foreach (var effect in spec.GaugeEffects)
        {
            if (!string.Equals(effect.Kind, "set", StringComparison.Ordinal))
                continue;
            if (!string.Equals(effect.Field, "active-song", StringComparison.Ordinal))
                continue;
            if (effect.Value is not ((int)BardSong.MagesBallad)
                and not ((int)BardSong.ArmysPaeon)
                and not ((int)BardSong.WanderersMinuet))
                continue;

            song = (BardSong)effect.Value;
            return true;
        }

        song = BardSong.None;
        return false;
    }
}
