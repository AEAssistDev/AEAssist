using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 搜索的**定价与候选资格**（纯函数面，从 `BardSequenceSearch` 拆出，T4a，2026-10-25）。
/// 两块职责：① 单发定价与终端存量（`ImmediateDamage` / `PartyCredit` / `TerminalStock` / `LeafScore`）；
/// ② 候选资格门（`IronJawsDue` / `PitchPerfectDue` / `ApexArrowDue`，以及它们的内部输入门
/// `IsDue` / `DamageOgcdDue`）。
/// **全部无状态**：帧事实、参数集与估值终点都按参数传入；`BardSequenceSearch` 保留同名公开成员作
/// 一行转发，调用点与测试一行不用改。行为与拆分前逐位相同（b5 等价门）。
/// </summary>
internal static class BardSequenceValuation
{
    // 这个爆发开关"该交了"：它自己那个 buff 已经不在身上（窗开着时再交是白交）。
    internal static bool IsDue(in BardRollout roll, BardAction action) => action switch
    {
        BardAction.RagingStrikes => roll.RagingRemainingMs == 0,
        BardAction.BattleVoice => roll.BattleVoiceRemainingMs == 0,
        BardAction.RadiantFinale => roll.RadiantFinaleRemainingMs == 0,
        BardAction.Barrage => roll.BarrageRemainingMs == 0,
        _ => true,
    };

    // 档③（纯伤害 oGCD）里"现在还不该交"的那几个。它们都是**攒到满档再打**的动作：
    // 早交的代价不在这一发上，而在"这层资源本来能换多少"——这类账 20 秒视界里看不见，
    // 所以只能把它写成候选资格（`CollectDamageOgcdShortlist` 的输入门），让搜索只在"该交"的时候动手。
    internal static bool DamageOgcdDue(in BardRollout roll, BardAction action, in BardTuning tuning) => action switch
    {
        BardAction.PitchPerfect => PitchPerfectDue(in roll, in tuning),
        _ => true,
    };

    /// <summary>
    /// **伶牙俐齿能不能进候选**：两条 DoT 都在场（它自己是 `RefreshOnly`），并且
    /// **要么**接近"再晚就保不住快照"（<see cref="BardSafetyPolicy.MustRefresh"/>，含用户的安全冗余），
    /// **要么**此刻的倍率比身上那份快照高过 <see cref="BardDotValuation.RefreshRatioThreshold"/>。
    /// **没有"剩余 ≤ 8 秒"这条窗口**：估值侧的 <see cref="TerminalStock"/> 已把 DoT 跳数截到固定
    /// 终点，刷新不再靠"把尾巴往后推"白赚，于是窗口这道补丁退场。保留的两条是**确定性**约束：缺一条
    /// 时它只是一发 100 的白板，而倍率升级是"这一拍不打、后面就拍不到"的时序事实。
    /// **放宽成"两条在场即可"会崩**（实测 2026-10-25）：`Selection` 从 **29 614.02 掉到
    /// 29 036.14（−2.05 %）**——常驻候选挤掉了更好的 GCD。
    /// </summary>
    /// <param name="state">这一拍打之前的投影状态（判倍率用）。</param>
    /// <param name="safetyMs">用户可调的安全冗余（毫秒，默认 <see cref="DefaultIronJawsSafetyMs"/>）。</param>
    /// <param name="tuning">当次参数集（倍率比门槛读 <see cref="BardTuning.DotRefreshRatio"/>）。</param>
    public static bool IronJawsDue(in BardRollout roll, in BardState state, long safetyMs, in BardTuning tuning)
    {
        if (roll.CausticRemainingMs <= 0 || roll.StormRemainingMs <= 0)
            return false;
        if (BardSafetyPolicy.MustRefresh(in roll, in state, safetyMs))
            return true;
        var mNow = BardDamageModel.CurrentMultiplier(in state);
        return BardDotValuation.ShouldRefresh(mNow, roll.CausticSnapshotMultiplier, tuning.DotRefreshRatio)
               || BardDotValuation.ShouldRefresh(mNow, roll.StormSnapshotMultiplier, tuning.DotRefreshRatio);
    }

    /// <summary>
    /// **这一拍必须补 DoT**：一行转发，判据与完整文档在 <see cref="BardSafetyPolicy.MustRefresh"/>。
    /// </summary>
    public static bool IronJawsMustRefresh(in BardRollout roll, in BardState state, long safetyMs) =>
        BardSafetyPolicy.MustRefresh(in roll, in state, safetyMs);

    /// <summary>
    /// **完美音调该交了**：满层立刻交，不满层只有"**再落一层诗心已经来不及**"才提前交。
    /// **为什么必须满层**：完美音调按层取档 1 / 2 / 3 = 100 / 220 / 360（
    /// <see cref="BardDamageModel.PitchPerfectPotency"/>），换成"每层换多少威力"是 100 / 110 / 120
    /// ——**边际递增**，同样花掉三层，一层就放只能拿 100、攒满能拿 360。
    /// 放它又**不花 GCD**（oGCD、零复唱代价），所以"等"在算术上只有一种代价：
    /// 切歌清空诗心（世界 `SetSong` 与量谱到期都清零）。这就是唯一的放行条件。
    /// **"来不及"要按下一跳诗心的实际相位判**（<see cref="BardRollout.MsToNextDotTick"/>），
    /// 不能按"还差几层 × 3 秒"估：那一版把"5.5 秒后切歌、下一跳 3 秒后到"判成了来不及，于是
    /// 2 层就打了出去，3 秒后那一层又攒回来，切歌前再补一发 1 层——真机 2026-10-25 的
    /// "两层打出去、切歌前又补一层"就是这么来的。现在的判据是：**下一跳落在切歌之后**才放（留
    /// `BardTuning.PitchPerfectSlackMs` 让这一发 oGCD 插得进去）。
    /// 满层之后还必须**马上**放：满层时再落一层是白丢
    /// （<see cref="BardRollout.RepertoireOverflowPotency"/> + 那 5 点灵魂之声）。
    /// </summary>
    /// <param name="tuning">当次参数集（收尾余量读 <see cref="BardTuning.PitchPerfectSlackMs"/>）。</param>
    public static bool PitchPerfectDue(in BardRollout roll, in BardTuning tuning)
    {
        if (roll.Song != BardSong.WanderersMinuet || roll.Repertoire <= 0)
            return false;
        if (roll.Repertoire >= roll.MaxRepertoire)
            return true;
        // 截止时刻是**切歌点**，不是歌的自然到期：`BardSongSchedule` 在剩余 2 秒时就切下一首（43 秒切），
        // 最后那 2 秒本来就不属于放浪神。下一跳诗心早于截止就能等它，否则现在交。
        var deadlineMs = roll.SongRemainingMs - BardSongSchedule.CutLeadMs(BardSong.WanderersMinuet);
        return deadlineMs <= roll.MsToNextDotTick() + tuning.PitchPerfectSlackMs;
    }

    // 绝峰箭的灵魂之声档（80）——它与 `BardRollout` / 世界的授予条件同一个数，读那边，不另写一份。
    private const int ApexBlastThreshold = BardRollout.BlastArrowSoulVoiceThreshold;

    /// <summary>
    /// **绝峰箭该交了**：灵魂之声满 100 立刻交；80–99 只差"爆破箭门槛已经够"的那一段，等爆发窗；
    /// 80 以下不交。判据来自"每点灵魂之声换多少威力"这张表：
    /// <code>
    /// 灵魂之声 20：绝峰箭 140 → 对 220 的填充是 **−80**（花掉整条量谱还倒亏）
    /// 灵魂之声 40：280 → +60，但要 8 跳才攒回来（每点 1.5 威力）
    /// 灵魂之声 80：560 + 爆破箭 700 → 1260 占两格 GCD，净 +820（每点 10.3，**最高**）
    /// 灵魂之声 100：700 + 700 → 1400 占两格，净 +960（每点 9.6）
    /// </code>
    /// 所以 <b>80 是唯一该动手的档</b>：它同时拿到 700 的爆破箭，而 80 → 100 那 20 点只多 140 威力。
    /// 唯一的例外是爆发窗——同样的 1260 威力在窗里是 1260 × 1.23，多出来的 ~290 比"多攒 20 点"
    /// 那 140 值钱，所以窗口在 <see cref="BardTuning.ApexHoldForWindowMs"/> 内打开时先压着。
    /// 压着的代价由量谱自己记（满 100 时每落一层 `SoulVoiceOverflowPotency`），
    /// 窗口太远（> 5 秒）就现在打——这就是"接受一点溢出 还是 等爆发"的期望比较。
    /// </summary>
    /// <param name="windowStartRelativeMs">规划窗起点（相对根帧）；<see cref="BardSequenceSearch.NoWindowGate"/> = 不做开窗规划。</param>
    /// <param name="tuning">当次参数集（压窗窗口读 <see cref="BardTuning.ApexHoldForWindowMs"/>）。</param>
    public static bool ApexArrowDue(in BardRollout roll, long windowStartRelativeMs, in BardTuning tuning)
    {
        if (roll.SoulVoice >= BardRollout.MaxSoulVoice)
            return true;
        if (roll.SoulVoice < ApexBlastThreshold)
            return false;
        if (windowStartRelativeMs == BardSequenceSearch.NoWindowGate || windowStartRelativeMs <= tuning.WindowGateLeadMs)
            return true;
        return windowStartRelativeMs > tuning.ApexHoldForWindowMs;
    }

    // ── 定价 ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 这一发**立刻**打出的伤害（伤害单位 = 威力 × 增伤倍率，与 `BardDamageModel.ExpectedDamage` 同口径）。
    /// 三类分开写，这是本类的自有口径（不是 `ExpectedDamage` 的替代）：
    /// <list type="bullet">
    /// <item>**爆发开关与歌**（`BurstCooldown` / `Song`）：0。它们的价值**已经**在 rollout 的状态里
    /// （倍率随 buff 累加、歌写在 <see cref="BardRollout.Song"/> 上、尾声换成光明神的层数），
    /// 后续每一发都按 buff 后的倍率定价——再把 `ExpectedDamage` 里那份"窗内增量"加一遍就是双记。</item>
    /// <item>**三条 DoT**（`Dot` / `DotRefresh`）：只算**本体**（`BasePotency × 当前倍率`）。跳伤由
    /// <see cref="BardRollout.Advance"/> 在跳点上结算、视界外的剩余由终止存量补——用
    /// `ExpectedDamage` 的"15 跳刷新增益"会把同一批跳数记两遍。</item>
    /// <item>**其它**：`ExpectedDamage`（它本来就是"这一发的直伤 × 当前倍率"）。</item>
    /// </list>
    /// </summary>
    /// <param name="state">这一发打出去**之前**的状态（决定倍率与资源）。</param>
    public static float ImmediateDamage(in BardState state, BardAction action)
    {
        ref readonly var def = ref BardActions.Of(action);
        if ((def.Tags & (BardActionTag.BurstCooldown | BardActionTag.Song)) != 0)
            return 0f;
        if ((def.Tags & (BardActionTag.Dot | BardActionTag.DotRefresh)) != 0)
            return def.BasePotency * BardDamageModel.CurrentMultiplier(in state);
        return BardDamageModel.ExpectedDamage(in state, action);
    }

    /// <summary>
    /// 团辅的**队伍那份增量**（θ = <see cref="BardTuning.PartyBuffWeight"/>）。两条口径：
    /// <list type="bullet">
    /// <item>**战斗之声 / 光明神**：它们自己的"自身增量"代理就是 `ExpectedDamage`（直击率 +20 %、
    /// 每层尾声 +2 % × 窗内威力），队伍那份按 θ 倍计。</item>
    /// <item>**三首歌**：`ExpectedDamage` 是"换歌 = 新覆盖 − 当前剩余"，那一大笔机会成本在 rollout 里
    /// **没有**被建模成收益（搜索不拿它做决策），乘 θ 会把它放大成"永远别换歌"。所以歌按**覆盖期的
    /// 自身增益**计：`θ × 格数 × 220 × M × RelativeGain(歌)`——θ 在这里只回答"队伍那份值多少"，
    /// 不承担补窗内伤害的活。</item>
    /// </list>
    /// </summary>
    /// <param name="tuning">当次参数集（θ 读 <see cref="BardTuning.PartyBuffWeight"/>）。</param>
    public static float PartyCredit(in BardState state, BardAction action, in BardTuning tuning)
    {
        if (!BardDamageModel.IsPartyBuffAction(action))
            return 0f;
        var weight = tuning.PartyBuffWeight;
        ref readonly var def = ref BardActions.Of(action);
        if ((def.Tags & BardActionTag.Song) != 0)
        {
            var slots = BardWindowSchedule.GcdSlots(
                BardSongCoverage.SongDurationMs, BardWindowSchedule.DefaultGcdMs, state.GcdRemainingMs);
            return weight * slots * BardWindowSchedule.DefaultPotencyPerGcd
                   * BardDamageModel.CurrentMultiplier(in state)
                   * BardSongCoverage.RelativeGain(SongOf(action));
        }

        return weight * BardDamageModel.ExpectedDamage(in state, action);
    }

    /// <summary>
    /// **终止存量**：搜索结束时，这份状态在**视界之外**还值多少伤害——**只有两条 DoT 的跳数**
    /// （按各自快照倍率）。不补这一项，"挂上 DoT 就结束"的序列会被误判成亏。
    /// **P4a 试过把资源 / proc / 复唱也折进来**，三种口径都**比只算 DoT 更差**（27 577.01 →
    /// 24 769 / 27 135 / 27 425），所以那四项没有接进来。
    /// **跳数按"固定终点"截断**（根帧 + 一个 DoT 周期，再被战斗结束夹住）：能计的是终点之前按整
    /// 3 000 ms 块算的那几跳（**下界**，真实相位最多让每条 DoT 少算一跳）。终点**不能**取搜索视界
    /// （~20 秒）：15 跳本来就在视界之外，按视界剪会把这一项归零；终点之外的状态记 0。
    /// </summary>
    /// <param name="roll">要估的节点（视界末端的那份状态）。</param>
    /// <param name="horizonEndMs">估值终点的时刻，与 <see cref="BardRollout.NowMs"/> 同一根轴（决策帧为 0，根帧起算）；<see cref="long.MaxValue"/> = 不截断。</param>
    public static double TerminalStock(in BardRollout roll, long horizonEndMs)
    {
        var horizonMs = horizonEndMs == long.MaxValue ? long.MaxValue : Math.Max(0L, horizonEndMs - roll.NowMs);
        var maxTicks = roll.TargetRemainingLifeMs < 0
            ? BardDotValuation.DotFullTicks
            : (int)Math.Clamp(
                roll.TargetRemainingLifeMs / BardDotValuation.DotTickMs,
                0,
                BardDotValuation.DotFullTicks);
        var caustic = BardDotValuation.TicksLeftForDamage(TicksInsideHorizon(roll.CausticRemainingMs, horizonMs), maxTicks);
        var storm = BardDotValuation.TicksLeftForDamage(TicksInsideHorizon(roll.StormRemainingMs, horizonMs), maxTicks);
        var offMaxTicks = roll.OffTargetRemainingLifeMs < 0
            ? BardDotValuation.DotFullTicks
            : (int)Math.Clamp(
                roll.OffTargetRemainingLifeMs / BardDotValuation.DotTickMs,
                0,
                BardDotValuation.DotFullTicks);
        var offCaustic = BardDotValuation.TicksLeftForDamage(
            TicksInsideHorizon(roll.OffCausticRemainingMs, horizonMs), offMaxTicks);
        var offStorm = BardDotValuation.TicksLeftForDamage(
            TicksInsideHorizon(roll.OffStormRemainingMs, horizonMs), offMaxTicks);
        return (caustic * BardDotValuation.CausticTickPotency * roll.CausticSnapshotMultiplier)
               + (storm * BardDotValuation.StormTickPotency * roll.StormSnapshotMultiplier)
               + (offCaustic * BardDotValuation.CausticTickPotency * roll.OffCausticSnapshotMultiplier)
               + (offStorm * BardDotValuation.StormTickPotency * roll.OffStormSnapshotMultiplier);
    }

    /// <summary>终止存量（不截断）：公式本身，公开给测试与离线复算。</summary>
    public static double TerminalStock(in BardRollout roll) => TerminalStock(in roll, long.MaxValue);

    // 估值终点之前计入的跳数：`floor(min(剩余, 窗口) / 3 000)`。**这是下界**——真实第一跳落在
    // `MsToNextDotTick()` 之后，相位残差最多让每条 DoT 少算一跳（四个 DoT 就是四跳）。
    // 试过按相位做实（`1 + (limit - first) / 3 000`）：`Selection` 从 29 614.02 掉到 **29 523.43**
    // （−0.31 %），所以保留这个下界近似，并把"±1 跳"写进文档（`valuation.md`、方案 §4.3-P2）。
    internal static long TicksInsideHorizon(long remainingMs, long horizonMs) =>
        remainingMs < horizonMs ? remainingMs : horizonMs;

    /// <summary>
    /// **节点分**：`Damage + TerminalStock(DoT)`。两项都按 <paramref name="horizonEndMs"/> 的口径计价。
    /// </summary>
    /// <param name="roll">要估的节点（视界末端的那份状态）。</param>
    /// <param name="horizonEndMs">DoT 估值终点（`long.MaxValue` = 不截断）。</param>
    public static double LeafScore(in BardRollout roll, long horizonEndMs) =>
        roll.Damage + TerminalStock(in roll, horizonEndMs);


    // 歌动作 → 歌枚举（`BardSongCoverage` 的增益表按枚举取值）。
    internal static BardSong SongOf(BardAction action) => action switch
    {
        BardAction.WanderersMinuet => BardSong.WanderersMinuet,
        BardAction.MagesBallad => BardSong.MagesBallad,
        BardAction.ArmysPaeon => BardSong.ArmysPaeon,
        _ => BardSong.None,
    };

    // P6：当前歌只剩 `CutLeadMs` 时，允许提前切到循环里的下一首。**不唱满 45 秒**：
    // 43 / 43 / 34 的分配多给贤者（期望威力高于军神），并保证 120 秒周期内没有无歌空档。
    // 复唱没转好时 `CanUse` 已经挡掉，这里不再判。
    internal static bool IsSongCutDue(in BardRollout roll, BardAction action) =>
        roll.Song != BardSong.None
        && roll.SongRemainingMs <= BardSongSchedule.CutLeadMs(roll.Song)
        && action == BardSongSchedule.Action(BardSongSchedule.Next(roll.Song));
}