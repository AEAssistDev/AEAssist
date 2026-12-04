using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 歌轴的周期算术：三首歌唱多长、什么时候切下一首、下一首是哪首。
///
/// <para>三首歌复唱都是 120 秒，自然时长合计 135 秒；要排成不留空档的轴，三段合计不能超过 120 秒 + 余量：
/// 余量 0 时是 43 / 43 / 34，出厂余量时是 43 / 43 / 35.5。唱满 45 秒会让下一首的复唱还没转好，出现无歌空档。</para>
/// <para>周期锚点是爆发窗，不是永远 120 秒：时间轴声明了 <see cref="TimelineBurstMode.Allowed"/> 时段时由 <see cref="TryCycleFromBurstWindows"/> 推出来。</para>
/// <para>歌的顺序与时长是版本先验（见 <see cref="Next"/>），换版本要按新的歌价值表重算这三个数字。</para>
/// </summary>
public static class BardSongCycle
{
    /// <summary>一首歌的自然时长（毫秒）。</summary>
    public const long SongDurationMs = GeneratedFacts.SongDurationMs;

    /// <summary>一个完整歌 + 爆发周期的长度（毫秒）：放浪神复唱 120 秒。</summary>
    public const long CycleMs = GeneratedFacts.SongCycleMs;

    /// <summary>两首团辅歌的提前量（毫秒）：各自要在团辅窗之前重唱，固定让出 2 秒；军神段由周期剩多少推出来。</summary>
    public const long LeadMs = 2_000;

    /// <summary>军神段的保底下限（毫秒）：算出来比它还短说明周期常量配错了，回退到 43/43/34。</summary>
    public const long MinArmysMs = 20_000;

    /// <summary>从时间轴接受的最小爆发周期（毫秒）：超出范围多半是漏了一条爆发窗，宁可退回复唱周期。</summary>
    public const long MinBurstCycleMs = 90_000;

    /// <summary>见 <see cref="MinBurstCycleMs"/>。</summary>
    public const long MaxBurstCycleMs = 200_000;

    /// <summary>歌轴每个周期的显式余量（毫秒）：出厂 0（硬 120 秒），允许 <see cref="MinCycleSlackMs"/>..<see cref="MaxCycleSlackMs"/>。</summary>
    /// <para>歌轴周期 = <see cref="CycleMs"/> + slack；余量 0 时三段合计正好一个复唱周期（43 / 43 / 34 秒），
    /// 切歌由<b>绝对网格</b>判（<c>BardScheduler.TryDueSong</c>：过圈锚点 + 本首偏移就切），
    /// 所以「复唱就绪 → 真正切进去」晚到的那一格只让本首短一点，不折成周期漂移——旧版按剩余量切，
    /// 每圈累计 +1.2 秒，三圈之后放浪神（提前量 2 秒）就落到猛者之后了。</para>
    /// <para>余量全落在军神段，它同时是让位记账的预算上界（<c>BardScheduler.CanDeferSongCut</c>）：
    /// 余量 0 时这条让位（完美音调先占一格）自动关闭，切歌不再为诗心让位。</para>
    public const long DefaultCycleSlackMs = 0;

    /// <summary>允许的最小余量（毫秒）：0 = 不买余量（三段合计正好 120 秒，切点与复唱就绪重合）。</summary>
    public const long MinCycleSlackMs = 0;

    /// <summary>允许的最大余量（毫秒）：再大会把军神拉到接近 45 秒、或每圈留下空窗。</summary>
    public const long MaxCycleSlackMs = 5_000;

    /// <summary>放浪神段长度：歌自然时长减去团辅歌的提前量（45 − 2 = 43 秒）。</summary>
    public static long WanderersCutMs => SongDurationMs - LeadMs;

    /// <summary>贤者段长度：与放浪神同为团辅歌，同样让出 2 秒（43 秒）。</summary>
    public static long MagesCutMs => SongDurationMs - LeadMs;

    /// <summary>一个周期里三首各唱多久；周期 = 爆发周期 + <see cref="SlackMs"/>。</summary>
    /// <para>三首复唱都是 120 秒，但「下一次重唱」等的是同一个周期回到它，所以只要每首不超过 45 秒，周期拉到 135 秒内都能排满。</para>
    /// </summary>
    /// <param name="WanderersMs">放浪神段长度。</param>
    /// <param name="MagesMs">贤者段长度。</param>
    /// <param name="ArmysMs">军神段长度。</param>
    /// <param name="CycleMs">这一圈爆发周期（两个爆发窗起点的间隔），不含余量。</param>
    /// <param name="SlackMs">这一圈买到的余量（<see cref="RecastMarginMs"/> 就是它）。</param>
    public readonly record struct Layout(long WanderersMs, long MagesMs, long ArmysMs, long CycleMs, long SlackMs = 0)
    {
        /// <summary>歌轴一圈的实际长度（周期 + 余量）。</summary>
        public long PeriodMs => CycleMs + SlackMs;

        /// <summary>三首歌合计时长。</summary>
        public long TotalMs => WanderersMs + MagesMs + ArmysMs;

        /// <summary>排满之后剩下的无歌空窗（0 = 刚好接上；周期 + 余量 &gt; 135 秒时才有）。</summary>
        public long GapMs => Math.Max(0, PeriodMs - TotalMs);

        /// <summary>每首歌「复唱就绪 → 下一次切进去」的余量（毫秒）：三首歌同一个数，等于 <see cref="SlackMs"/>。</summary>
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

    /// <summary>按周期排出三首各唱多久。</summary>
    /// <para>起点是两首团辅歌各让出 2 秒（<see cref="LeadMs"/>），军神段吃掉剩余；军神放不下时先拉长两首团辅歌，</para>
    /// <para>三首都满还有剩就留空窗；周期太短则把两首团辅歌压短给军神保底。余量只加在军神段。</para>
    /// <param name="cycleMs">两个爆发窗起点的间隔；0/负数按 <see cref="CycleMs"/>（120 秒）处理。</param>
    /// <param name="slackMs">本圈余量（毫秒，夹在 <see cref="MinCycleSlackMs"/>..<see cref="MaxCycleSlackMs"/>；0 = 不买余量）。</param>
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

        // CycleMs 存爆发周期（不含余量），余量单独存：「爆发网格 120 秒、歌轴 121.5 秒」才能在类型上表达。
        return new Layout(wanderers, mages, armys, cycleMs > 0 ? cycleMs : CycleMs, slack);
    }

    /// <summary>这首歌在轴上应该唱多久（毫秒）；无歌返回 0。</summary>
    /// <param name="song">歌（量谱枚举值）。</param>
    /// <param name="cycleMs">爆发周期；0 = 不知道，按 120 秒。</param>
    /// <param name="slackMs">本圈余量（见 <see cref="DefaultCycleSlackMs"/>）；0 = 不买余量。</param>
    public static long CutDurationMs(BardSong song, long cycleMs = 0, long slackMs = 0) =>
        LayoutFor(cycleMs, slackMs).DurationOf(song);

    /// <summary>离自然到期还有多久就开始切：提前量 = 歌自然时长 − 切歌时长。</summary>
    /// <para>出厂参数下放浪神/贤者提前 2 秒（43 秒切）、军神提前 9.5 秒（35.5 秒切）；周期变长时提前量跟着变小。</para>
    /// <param name="song">歌（量谱枚举值）；无歌返回 0。</param>
    /// <param name="cycleMs">爆发周期；0 = 不知道，按 120 秒。</param>
    /// <param name="slackMs">本圈余量（见 <see cref="DefaultCycleSlackMs"/>）；0 = 不买余量。</param>
    public static long CutLeadMs(BardSong song, long cycleMs = 0, long slackMs = 0) =>
        LayoutFor(cycleMs, slackMs).LeadOf(song);

    /// <summary>周期里的下一首：放浪神 → 贤者 → 军神 → 放浪神。</summary>
    /// <para>顺序是版本先验（放浪神给爆发窗、贤者的诗心换碎心箭减复唱、军神只给每层 4% 加速），改版本要重算。</para>
    /// <param name="song">当前歌；无歌（<see cref="BardSong.None"/>）时给出周期的起点（放浪神）。</param>
    public static BardSong Next(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => BardSong.MagesBallad,
        BardSong.MagesBallad => BardSong.ArmysPaeon,
        _ => BardSong.WanderersMinuet,
    };

    /// <summary>从时间轴的爆发时段推「两个爆发窗起点之间的间隔」；推不出来返回 <c>false</c>。</summary>
    /// <para>只认 <see cref="TimelineBurstMode.Allowed"/>：Forbidden 段的起点不是爆发点。缺任意一头就不编，退回 120 秒复唱周期。</para>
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

    /// <summary>这一发是不是「唱某首歌」；是的话输出它会把 <see cref="PlanGaugeField.ActiveSong"/> 设成什么。</summary>
    /// <para>判据取自事实表的 GaugeEffects 形状（set / active-song），不写死歌的 id。</para>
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
