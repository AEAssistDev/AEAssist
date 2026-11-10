using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;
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
/// 三段的长度就必须合计正好 120 秒，于是只能切短：<c>43 / 43 / 34</c>。
/// 唱满 45 秒的后果不是"多唱了两秒"，而是**下一首歌的复唱还没转好**，
/// 于是从当前歌自然到期到下一首可唱之间出现一段无歌空档——实测（2026-11-05，lindwurm）
/// 军神在 51.3 秒起唱、唱到自然到期 96.3 秒，而贤者要到 130.7 秒才转好，
/// 中间 **34.4 秒完全没有歌**：诗心判定停摆、军神加速消失、灵魂之声不再增长。
/// </para>
/// <para>
/// 用户 2026-11-05 的原话："bard 的歌曲持续 45 秒没有意义，因为第 45 秒的那一跳刚好遇到歌曲结束，
/// 所以一般是提前切歌。"
/// </para>
///
/// <para>
/// <b>为什么是 43 / 43 / 34 而不是别的分法。</b>贤者的期望威力高于军神（贤者每次诗心给碎心箭一族
/// 减 7.5 秒复唱，军神给的是 4%/层的加速），所以多给贤者、少给军神。唯一的经验值是两首团辅歌
/// 各自让出的 2 秒（<see cref="LeadMs"/>）：它们必须在团辅窗之前重唱。军神段由周期剩多少推出来，
/// 不是手写的 34。
/// </para>
///
/// <para>
/// <b>周期不是永远 120 秒。</b>120 秒只是"三首歌复唱都是 120 秒"时的巧合。真正的锚点是**爆发窗**：
/// 副本第二轮爆发在 130 秒，歌轴就该排成 43-43-44；在 140 秒就是 45-45-45 再空 5 秒
/// （用户 2026-11-08 的原话）。周期由 <see cref="LayoutFor"/> 消费：时间轴声明了 `Allowed` 爆发时段时，
/// 由 <see cref="TryCycleFromBurstWindows"/> 从相邻两个起点算出来；没有时间轴才退回
/// <see cref="CycleMs"/>。**歌的顺序与时长都是版本先验**（见 <see cref="Next"/> 的注释），
/// 换版本要按新的歌价值表重算，不能照抄这三个数字。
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

    /// <summary>保底方案：周期常量异常时用的手调值（43 / 43 / 34）。</summary>
    public const long FallbackCutMs = 43_000;

    /// <summary>
    /// 从时间轴接受的最小/最大爆发周期（毫秒）：超出这个范围的"间隔"多半是漏了一条爆发窗，
    /// 拿来排歌轴会让三首歌排成一条错位的时间轴，所以宁可退回复唱周期。
    /// </summary>
    public const long MinBurstCycleMs = 90_000;

    /// <summary>见 <see cref="MinBurstCycleMs"/>。</summary>
    public const long MaxBurstCycleMs = 200_000;

    /// <summary>放浪神段长度：歌自然时长减去团辅歌的提前量（45 − 2 = 43 秒）。</summary>
    public static long WanderersCutMs => SongDurationMs - LeadMs;

    /// <summary>贤者段长度：与放浪神同为团辅歌，同样让出 2 秒（43 秒）。</summary>
    public static long MagesCutMs => SongDurationMs - LeadMs;

    /// <summary>
    /// 军神段长度：**由周期剩多少推出来**（120 − 43 − 43 = 34 秒）。算出来越界（≤ <see cref="MinArmysMs"/>
    /// 或 &gt; 歌自然时长）时回退到保底方案，不让一个错常量变成"军神唱 0 秒"。
    /// </summary>
    public static long ArmysCutMs
    {
        get
        {
            var remaining = CycleMs - WanderersCutMs - MagesCutMs;
            return remaining is >= MinArmysMs and <= GeneratedFacts.SongDurationMs ? remaining : FallbackCutMs;
        }
    }

    /// <summary>
    /// 一个周期里三首各唱多久。<see cref="CycleMs"/> 是两个爆发窗起点的间隔：歌轴跟着它排，
    /// 不是一条固定的 43/43/34。
    ///
    /// <para>
    /// **为什么可以超过 120 秒。**三首歌各自复唱 120 秒，但"这首歌下一次重唱"要等的是
    /// **同一个周期回到它**（第 130 秒的放浪神），不是 120 秒那一刻。所以只要每首不超过自然时长 45 秒，
    /// 周期拉长到 135 秒以内都能排满；超过 135 秒的部分只能留空窗（用户 2026-11-08）。
    /// </para>
    /// </summary>
    /// <param name="WanderersMs">放浪神段长度。</param>
    /// <param name="MagesMs">贤者段长度。</param>
    /// <param name="ArmysMs">军神段长度。</param>
    /// <param name="CycleMs">这一段歌轴覆盖的周期（两个爆发窗起点的间隔）。</param>
    public readonly record struct Layout(long WanderersMs, long MagesMs, long ArmysMs, long CycleMs)
    {
        /// <summary>三首歌合计时长。</summary>
        public long TotalMs => WanderersMs + MagesMs + ArmysMs;

        /// <summary>排满之后剩下的无歌空窗（0 = 刚好接上；周期 &gt; 135 秒时才有）。</summary>
        public long GapMs => Math.Max(0, CycleMs - TotalMs);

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

        /// <summary>这首歌在周期里的起点；无歌返回 0。</summary>
        public long OffsetOf(BardSong song) => song switch
        {
            BardSong.MagesBallad => WanderersMs,
            BardSong.ArmysPaeon => WanderersMs + MagesMs,
            _ => 0,
        };
    }

    /// <summary>
    /// 按周期排出三首各唱多久。
    ///
    /// <para>
    /// 起点是"两首团辅歌各让出 2 秒"（<see cref="LeadMs"/>，唯一的经验值），军神段吃掉剩余：
    /// 120 秒周期 ⇒ 43/43/34（与旧行为逐位一致）。军神段放不下时（周期 &gt; 129 秒），
    /// 先把两首团辅歌往 45 秒拉（各还有 2 秒余量、余数给贤者），三首都满还有剩就留空窗；
    /// 周期太短（&lt; 106 秒）则把两首团辅歌压短给军神保底。
    /// </para>
    /// </summary>
    /// <param name="cycleMs">两个爆发窗起点的间隔；0/负数按 <see cref="CycleMs"/>（120 秒）处理。</param>
    public static Layout LayoutFor(long cycleMs)
    {
        var cycle = cycleMs > 0 ? cycleMs : CycleMs;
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

        return new Layout(wanderers, mages, armys, cycle);
    }

    /// <summary>这首歌在轴上应该唱多久（毫秒）；无歌返回 0。</summary>
    /// <param name="song">歌（量谱枚举值）。</param>
    /// <param name="cycleMs">爆发周期；0 = 不知道，按 120 秒。</param>
    public static long CutDurationMs(BardSong song, long cycleMs = 0) => LayoutFor(cycleMs).DurationOf(song);

    /// <summary>
    /// 离自然到期还有多久就开始切：提前量 = 歌自然时长 − 切歌时长。120 秒周期下放浪神/贤者 2 秒（43 秒切）、
    /// 军神 11 秒（34 秒切）；周期变长时提前量跟着变小（45 秒切 = 0）。
    /// </summary>
    /// <param name="song">歌（量谱枚举值）；无歌返回 0。</param>
    /// <param name="cycleMs">爆发周期；0 = 不知道，按 120 秒。</param>
    public static long CutLeadMs(BardSong song, long cycleMs = 0) => LayoutFor(cycleMs).LeadOf(song);

    /// <summary>
    /// 周期里的下一首：放浪神 → 贤者 → 军神 → 放浪神。
    ///
    /// <para>
    /// **这条顺序是先验知识，不是永恒事实**（用户 2026-11-08）。它成立是因为当前版本里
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

    /// <summary>歌在一个周期里的起点偏移（毫秒）：放浪神从 0 开始；贤者接在放浪神切歌时长之后；
    /// 军神接在前两段之后。只由切歌时长推出，不写死 43 / 34。</summary>
    /// <param name="song">当前歌（<see cref="BardSong.None"/> 无周期位置，按 0）。</param>
    /// <param name="cycleMs">爆发周期；0 = 不知道，按 120 秒。</param>
    public static long CycleOffsetMs(BardSong song, long cycleMs = 0) => LayoutFor(cycleMs).OffsetOf(song);

    /// <summary>
    /// 距**下一次放浪神开始**还有多久（战斗毫秒）：即下一个放浪神爆发窗的兑现点。
    ///
    /// <para>
    /// 位置 = <see cref="CycleOffsetMs"/> + 当前歌已唱时长，对周期取模；
    /// 下一次放浪神在一个周期后的同一位置，所以返回 <c>周期 − 位置</c>。位置恰为 0（刚开始放浪神）时
    /// 返回整整一个周期，即严格晚于当前，与 <c>BardEventSchedule</c> 的"严格晚于"同口径。
    /// </para>
    /// </summary>
    /// <param name="song">当前歌。</param>
    /// <param name="songElapsedMs">当前歌已唱时长（毫秒，负数按 0）。</param>
    /// <param name="cycleMs">爆发周期；0 = 不知道，按 120 秒。</param>
    /// <param name="msUntil">输出：距下一次放浪神开始的毫秒数（返回 <c>true</c> 时有效）。</param>
    /// <returns>当前没有歌（<see cref="BardSong.None"/>）时返回 <c>false</c>，不编造位置。</returns>
    public static bool TryMsUntilNextWanderers(BardSong song, long songElapsedMs, long cycleMs, out long msUntil)
    {
        msUntil = 0;
        if (song == BardSong.None)
            return false;

        var layout = LayoutFor(cycleMs);
        var position = (layout.OffsetOf(song) + Math.Max(0, songElapsedMs)) % layout.CycleMs;
        msUntil = layout.CycleMs - position;
        return true;
    }

    /// <summary>
    /// 从时间轴的爆发时段推"两个爆发窗起点之间的间隔"；推不出来返回 <c>false</c>。
    ///
    /// <para>
    /// 只认 <see cref="TimelineBurstMode.Allowed"/>：`Forbidden` 段是"不许开"，它的起点不是爆发点。
    /// 取"最近一个已经开始的"与"下一个还没开始的"两条起点相减——这就是用户说的那种副本
    /// （第二轮 130 秒才进爆发 ⇒ 周期 130 秒 ⇒ 43-43-44）。缺任意一头就不编：木桩与离线路径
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
