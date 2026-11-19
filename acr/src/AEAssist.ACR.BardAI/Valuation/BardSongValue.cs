using AEAssist4.CombatRoutine.JobFacts;
using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 歌的**纯函数**定价：一首歌在它的剩余时间里还能吃到几拍诗心判定，
/// 每拍按"诗心 → 灵魂之声 / 完美音调 / 军神加速 / 贤者减复唱"折成等价威力，
/// 与 <see cref="BardDotValuation"/>、<see cref="BardExpectedGain"/> 同一个尺度（填充 220 = 1 个 GCD）。
///
/// <para>
/// **这个价钱做什么、不做什么**：`BardExpectedGain.Of` 把歌的剩余存量差额并进同一条收益，
/// 所以歌在候选域里有正值、能参与排序；但**什么时候切不由它决定**——切点来自
/// <see cref="Policy.SchedulePlan.SongAxis"/> 的排班项，`BardScheduler` 到点强制交出下一首，
/// 同时把其它换歌候选剔出候选域。这里的差分只在排班未覆盖时兜底、以及同一刻并列时裁决。
/// </para>
/// <para>
/// **拍点口径**：拍点在 3、6、…、42 秒（14 拍），45.0 秒不存在；42.0 秒切歌
/// 仍吃到第 14 拍，41.9 秒切只吃到 13 拍。这就是 <see cref="Ticks"/> 里那个
/// `min(elapsed + remaining, 45000 − 1)` 的来源，不是"少算一拍"。
/// </para>
/// <para>
/// **每拍价值是期望值**：每拍只有 <see cref="BardMechanics.ProcPermille"/>（80 %）的概率给诗心，
/// 所以三条通道（灵魂之声 / 歌专属收益）都先加起来再乘这个概率——概率是**一次**乘法，
/// 不是每条通道各乘一次（各乘一次会在两条通道同时成立时把方差算错）。
/// </para>
/// </summary>
public static class BardSongValue
{
    /// <summary>一个填充 GCD 的等价威力（爆发射击 220）：所有"每秒价值"都折到这个尺度。</summary>
    public static readonly float FillerGcdPotency = BardActions.Of(BardAction.BurstShot).BasePotency;

    /// <summary>
    /// 歌里还剩几拍判定。`elapsed` 是这首歌已经唱了多久，`remaining` 是它还剩余多久；
    /// 两者都从 0 起算到 <see cref="BardJobFacts.SongDurationMs"/>。
    ///
    /// <para>
    /// 末尾的 `− 1` 是判定边界本身：最后一拍在 42 秒，45.0 秒没有拍。
    /// 少了它会凭空多出一拍，症状是"唱满 45 秒的歌比 43 秒切的歌多值 1 拍"——
    /// 而两者拍数相同，这正是"多唱两秒"与"多算一拍"要区分的那件事。
    /// </para>
    /// </summary>
    public static int Ticks(long elapsedMs, long remainingMs)
    {
        var interval = BardMechanics.SongProcIntervalMs;
        var lastTickable = BardJobFacts.SongDurationMs - 1;
        var elapsed = Math.Clamp(elapsedMs, 0, lastTickable);
        var total = Math.Min(elapsed + Math.Max(0, remainingMs), lastTickable);
        return (int)((total / interval) - (elapsed / interval));
    }

    /// <summary>
    /// 一拍诗心判定的期望等价威力（已经乘过 80 % 的成功率）。`song` 是量谱枚举值
    /// （<see cref="BardMechanics.SongMagesBallad"/> 一类），0 表示没有歌。
    ///
    /// <para>
    /// 三条通道各自来自事实表，**不在这里写第二份数**：
    /// 灵魂之声 <c>SoulVoicePerRepertoire × SoulVoicePotencyPerPoint</c>（5 × 7 = 35 威力；
    /// 满层也给灵魂之声，见 `BardMechanics.GrantRepertoire`）；
    /// 放浪神 = 完美音调的**边际**档位（1/2/3 层 = 100/220/360 的差，满层为 0）；
    /// 军神 = 3 秒的 4 %/层加速（`BardMechanics.ActionSpeedMultiplier` 里"军神在唱"的那一档）；
    /// 贤者 = 7.5 秒碎心箭组复唱缩减按"碎心箭每秒威力"折。
    /// </para>
    /// </summary>
    public static float PerTick(int song, in PlannerState state)
    {
        if (song == 0)
            return 0f;

        var soulVoice = BardPotencyScalings.SoulVoicePotencyPerPoint * BardMechanics.SoulVoicePerRepertoire;
        var songBonus = song switch
        {
            _ when song == BardMechanics.SongWanderersMinuet =>
                PitchPerfectMarginal(BardMechanics.GaugeOf(in state, PlanGaugeField.Repertoire)),
            _ when song == BardMechanics.SongArmysPaeon =>
                PaeonHastePotency(BardMechanics.GaugeOf(in state, PlanGaugeField.Repertoire)),
            _ when song == BardMechanics.SongMagesBallad => BalladRepertoirePotency(),
            _ => 0f,
        };

        return (soulVoice + songBonus) * (BardMechanics.ProcPermille / 1_000f);
    }

    /// <summary>
    /// 一首歌在 <paramref name="state"/> 里还值多少等价威力：剩余拍数 × 每拍价值。
    /// **不是在唱这首就返回 0**（歌的存量只属于正在唱的那一首，换歌不会把旧歌的拍数带过来）。
    /// </summary>
    public static float Of(int song, in PlannerState state)
    {
        if (song == 0 || BardMechanics.SongOf(in state) != song)
            return 0f;

        var remaining = BardMechanics.GaugeOf(in state, PlanGaugeField.SongRemainingMs);
        if (remaining <= 0)
            return 0f;

        var elapsed = BardJobFacts.SongDurationMs - remaining;
        return Ticks(elapsed, remaining) * PerTick(song, in state);
    }

    /// <summary>
    /// 一次结算造成的歌价值变化（结算后 − 结算前）。歌没变（同一首、同一剩余）返回 0，
    /// 于是这个函数对 GCD / oGCD / 药水一律是 0，可以在 <see cref="BardExpectedGain.Of"/> 里无条件相加。
    ///
    /// <para>
    /// **换歌的对照项是"当前这首歌的剩余拍"**，不是"当前剩余拍 + 下一首将来的拍"：
    /// 后者会把"你迟早要唱下一首"算成不切歌的收益，于是任何切歌都是亏的。
    /// </para>
    /// <para>
    /// **这个差值恒为正，不能单独拿它决定切歌**：旧歌只剩几拍、新歌满 15 拍，任何一首新歌都比
    /// 剩下的旧歌"值钱"，于是只看它会在一帧里连按三首、然后八十秒无歌。约束它的地方是
    /// <see cref="Policy.BardScheduler.BlocksSongSwitch"/>——排班覆盖时换歌候选根本不进域；
    /// 这里的差分只在排班未覆盖时兜底与同刻并列时裁决。
    /// </para>
    /// <para>
    /// **换歌还会一次性清算两笔存量**（见 <see cref="SwitchStockDelta"/>）：被清零的诗心层数
    /// （完美音调就打不出来了）与军神切出去时发的 Muse（10 秒加速）。只算拍数差时这两笔都不在
    /// 账上，于是"带着两层诗心切歌"与"空手切歌"同价——所以这两笔必须单独结算。
    /// </para>
    /// </summary>
    public static float Delta(in PlannerState before, in PlannerState after)
    {
        var beforeSong = BardMechanics.SongOf(in before);
        var afterSong = BardMechanics.SongOf(in after);
        var beforeRemaining = beforeSong != 0
            ? BardMechanics.GaugeOf(in before, PlanGaugeField.SongRemainingMs)
            : 0;
        var afterRemaining = afterSong != 0
            ? BardMechanics.GaugeOf(in after, PlanGaugeField.SongRemainingMs)
            : 0;
        if (beforeSong == afterSong && beforeRemaining == afterRemaining)
            return 0f;

        return Of(afterSong, in after) - Of(beforeSong, in before)
               + SwitchStockDelta(beforeSong, afterSong, in before);
    }

    /// <summary>
    /// 换歌这一次性清算的两笔存量（等价威力，可负）：
    /// <list type="number">
    /// <item><b>−诗心存量</b>：<c>SingSong</c> 把 <c>Repertoire</c> 清零（`BardMechanics.cs:252-298`），
    /// 于是身上这几层完美音调再也打不出来。按**现在就能兑现的档位**计价
    /// （<see cref="BardDamageModel.PitchPerfectPotency"/>，1/2/≥3 = 100/220/360）——
    /// 这是保守下界：真留着还有机会攒到满层。</item>
    /// <item><b>+军神 Muse</b>：军神**还在唱**时切到贤者/放浪神，按切之前的诗心层数发 10 秒
    /// 1/2/4/12 % 加速（78 级特性）。这一笔是**换歌才有的收入**，
    /// 只在 <c>军神 → 贤者/放浪神</c> 且层数 &gt; 0 时成立；军神自然到期只存 Ethos，不发 Muse。</item>
    /// </list>
    /// </summary>
    private static float SwitchStockDelta(int beforeSong, int afterSong, in PlannerState before)
    {
        if (afterSong == 0 || afterSong == beforeSong)
            return 0f;
        if (beforeSong == 0)
            return 0f;

        // 歌已经到期时量谱是残留值（`ExpireSong` 会先把它清掉并结 Ethos），
        // 这种状态下既没有诗心可清算，也没有"Muse 还在唱的军神才发"这一说。
        var beforeRemaining = BardMechanics.GaugeOf(in before, PlanGaugeField.SongRemainingMs);
        if (beforeRemaining <= 0)
            return 0f;

        var repertoire = BardMechanics.GaugeOf(in before, PlanGaugeField.Repertoire);
        var value = 0f;
        if (repertoire > 0)
        {
            value -= BardDamageModel.PitchPerfectPotency(repertoire);
            value += MuseGrantPotency(beforeSong, afterSong, repertoire);
        }

        return value;
    }

    /// <summary>
    /// 军神切歌发的 Muse 值多少等价威力：10 秒里按 <paramref name="repertoire"/> 层对应的
    /// 1/2/4/12 % 加速多打出来的 GCD，按填充 220 折价。
    /// 层数用**切歌之前**的诗心（`BardMechanics.SingSong` 先读旧层数再清零）。
    /// </summary>
    private static float MuseGrantPotency(int beforeSong, int afterSong, int repertoire)
    {
        if (beforeSong != BardMechanics.SongArmysPaeon)
            return 0f;
        if (afterSong != BardMechanics.SongMagesBallad
            && afterSong != BardMechanics.SongWanderersMinuet)
            return 0f;

        var stacks = Math.Min(repertoire, BardMechanics.MuseMaxStacks);
        return SpeedPotency(stacks, BardMechanics.MuseDurationMs);
    }

    // 完美音调的边际档位：0/1/2 层时这一拍把层数推到 1/2/3，满层再加不涨威力。
    private static float PitchPerfectMarginal(int repertoire) => repertoire switch
    {
        <= 0 => BardDamageModel.PitchPerfectPotency(1),
        1 => BardDamageModel.PitchPerfectPotency(2) - BardDamageModel.PitchPerfectPotency(1),
        2 => BardDamageModel.PitchPerfectPotency(3) - BardDamageModel.PitchPerfectPotency(2),
        _ => 0f,
    };

    // 军神：每拍诗心 = 这一拍之后的层数所给的加速，持续一整拍（3 秒）。
    // 加速曲线读 `MuseSpeedMultiplier`（1/2/4/12 %），因为军神在唱时的那条加速与 Muse
    // 是同一份曲线，只是层数来源不同（`BardMechanics.ActionSpeedMultiplier`）。
    private static float PaeonHastePotency(int repertoire)
    {
        var stacks = Math.Clamp(repertoire + 1, 1, BardMechanics.MuseMaxStacks);
        return SpeedPotency(stacks, BardMechanics.SongProcIntervalMs);
    }

    /// <summary>
    /// <paramref name="stacks"/> 层加速在 <paramref name="durationMs"/> 里多打出来的 GCD 值多少等价威力。
    ///
    /// <para>
    /// 加速只改变"单位时间里塞得下几个 GCD"，所以在 `durationMs` 里多出来的 GCD 数 =
    /// <c>durationMs × (1/加速后GCD − 1/基准GCD)</c>；每个多出来的 GCD 按填充 220 计。
    /// 军神在唱时的每拍加速（3 秒）与切歌发的 Muse（10 秒）是**同一份算术**，只是时长不同——
    /// 两处各写一遍就会分叉，而分叉只表现为"某个时长下贵一点"，任何断言都看不出来。
    /// </para>
    /// </summary>
    private static float SpeedPotency(int stacks, long durationMs)
    {
        if (stacks <= 0 || durationMs <= 0)
            return 0f;

        var multiplier = BardMechanics.MuseSpeedMultiplier(stacks);
        var baseGcdMs = (double)BardJobFacts.GcdSlotMs;
        var hastedGcdMs = baseGcdMs * multiplier;
        if (hastedGcdMs <= 0d)
            return 0f;

        var extraGcdsPerMs = (1d / hastedGcdMs) - (1d / baseGcdMs);
        return (float)(extraGcdsPerMs * durationMs * FillerGcdPotency);
    }

    // 贤者：每拍诗心把碎心箭组复唱提前 7.5 秒，按"碎心箭本体威力 / 复唱秒数"折成那 7.5 秒的价值。
    private static float BalladRepertoirePotency()
    {
        var heartbreak = BardActions.Of(BardAction.HeartbreakShot);
        if (heartbreak.RecastMs <= 0f)
            return 0f;

        var perSecond = heartbreak.BasePotency / (heartbreak.RecastMs / 1_000f);
        return perSecond * (BardMechanics.BalladRecastReductionMs / 1_000f);
    }
}
