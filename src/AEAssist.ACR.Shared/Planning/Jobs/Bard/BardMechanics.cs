using AEAssist.ACR.Shared;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.Shared.Planning.Jobs.Bard;

/// <summary>
/// 诗人的量谱机制：歌、诗心、灵魂之声、军神的加护与遗志、尾声。
///
/// <para>
/// 这里的每条规则都对着世界侧的实现写（`test/AEAssist4.Simulation/BardGaugeModel.cs`），
/// 数值一律读 <see cref="GeneratedFacts.Gauge"/>。**同一条规则只能有一份算术**：
/// WP4 的职责就是拿本类型与世界的输出逐字段对账，若这里多算或少算一处，那里会红。
/// </para>
/// <para>
/// <b>两条 78 级特性的出口必须分开</b>（这是本项目反复出错的地方）：
/// </para>
/// <list type="bullet">
/// <item><description>① 军神**还在唱**时切到贤者/放浪神 → 按换歌前一瞬的诗心层数发 Muse（10 秒）；</description></item>
/// <item><description>② 军神**自然到期**（没有切歌）→ 只把诗心存成 Ethos（30 秒），**不发 Muse**。</description></item>
/// </list>
/// <para>
/// 把两者当一条就会写出"军神到期自动获得 12% 加速"这种在真机上不存在的效果，
/// 而且不会有任何单条断言发现——两者的可观测差别只在"到期之后那一刻有没有加速"。
/// </para>
/// </summary>
public static class BardMechanics
{
    private static readonly GeneratedGauge Facts = GeneratedFacts.Gauge;
    // ── 歌的量谱枚举值 ────────────────────────────────────────────────
    //
    // **这三个数不是 `GeneratedFacts.Gauge` 里那三个**：那三个是"这首歌的诗心上限"（0/4/3），
    // 名字曾是 `MagesBallad/ArmysPaeon/WanderersMinuet`，于是一个"在唱哪首"的问题
    // 会被一个"能存几层诗心"的数字回答，而 0 与 4 都不会抛。
    // 歌的取值来自 `BardSong`（None=0 / 贤者=1 / 军神=2 / 放浪神=3），是量谱载荷的编码，
    // 与本文件顶上的 `using` 一起构成唯一来源。

    /// <summary>贤者歌的量谱枚举值（1）。</summary>
    public const int SongMagesBallad = (int)BardSong.MagesBallad;

    /// <summary>军神歌的量谱枚举值（2）。</summary>
    public const int SongArmysPaeon = (int)BardSong.ArmysPaeon;

    /// <summary>放浪神歌的量谱枚举值（3）。</summary>
    public const int SongWanderersMinuet = (int)BardSong.WanderersMinuet;


    /// <summary>诗心上限：放浪神 3、军神 4、贤者 0（贤者不给层数，效果是即时减复唱）。</summary>
    public static int MaxRepertoireFor(int song)
    {
        // 三个上限读事实表（`RepertoireMax*`）。**不要把它们写成字面量**：
        // 它们是事实表已经发布过的数，写第二份就多了一个真相。
        if (song == SongMagesBallad)
            return Facts.RepertoireMaxMagesBallad;
        if (song == SongArmysPaeon)
            return Facts.RepertoireMaxArmysPaeon;
        if (song == SongWanderersMinuet)
            return Facts.RepertoireMaxWanderersMinuet;
        return 0;
    }

    /// <summary>灵魂之声上限。</summary>
    public static int MaxSoulVoice => Facts.SoulVoiceMax;

    /// <summary>军神加护的时长毫秒。</summary>
    public static long MuseDurationMs => Facts.MuseDurationMs;

    /// <summary>军神加护的层数上限。</summary>
    public static int MuseMaxStacks => Facts.MuseMaxStacks;

    /// <summary>军神遗志的时长毫秒。</summary>
    public static long EthosDurationMs => Facts.EthosDurationMs;

    /// <summary>每获得一层诗心同步的灵魂之声。</summary>
    public static int SoulVoicePerRepertoire => Facts.SoulVoicePerRepertoire;

    /// <summary>贤者歌每次获得诗心把碎心箭那一族复唱提前的量。</summary>
    public static long BalladRecastReductionMs => Facts.BalladRecastReductionMs;

    /// <summary>贤者歌减复唱指向的复唱组。</summary>
    public static int BalladRecastGroup => Facts.BalladRecastGroup;

    /// <summary>诗心判定的节拍（歌自己的 3 秒计时器）。</summary>
    public static long SongProcIntervalMs => Facts.SongProcIntervalMs;

    /// <summary>诗心节拍里"每几次成功几次"的周期长度（4/5 确定性近似）。</summary>
    public static int ProcCycleLength => Facts.ProcCycleLength;

    /// <summary>一个周期里成功的次数。</summary>
    public static int ProcSuccessesPerCycle => Facts.ProcSuccessesPerCycle;

    /// <summary>
    /// 军神加护的速度折扣（1 - 4%/层，最多 4 层）。返回的是**乘数**：0.88 表示 12% 加速。
    ///
    /// <para>
    /// 只认 Muse，不认 Ethos：官方词条只给 Muse 写威力，Ethos 是把层数存下来等下一次切歌用。
    /// </para>
    /// </summary>
    public static float MuseSpeedMultiplier(int museStacks)
    {
        if (museStacks <= 0)
            return 1f;
        var clamped = Math.Min(museStacks, Facts.MuseMaxStacks);
        var percent = Facts.MuseSpeedPercentByStack[Math.Min(clamped, Facts.MuseSpeedPercentByStack.Length - 1)];
        return 1f - (percent / 100f);
    }

    /// <summary>
    /// 动作速度乘数：军神在唱且身上有诗心 → 按层数 4%/层；否则看 Muse。两者不会同时生效
    /// （Muse 只在**离开**军神之后才有），所以这里是取舍而不是叠加。
    /// </summary>
    public static float ActionSpeedMultiplier(in PlannerState state)
    {
        var song = SongOf(state);
        var repertoire = GaugeOf(state, PlanGaugeField.Repertoire);
        if (song == SongArmysPaeon && repertoire > 0)
            return MathF.Max(0.84f, 1f - (0.04f * repertoire));

        var museStacks = GaugeOf(state, PlanGaugeField.MuseStacks);
        var museRemaining = GaugeOf(state, PlanGaugeField.MuseRemainingMs);
        if (museRemaining > 0 && museStacks > 0)
            return MathF.Max(0.88f, MuseSpeedMultiplier(museStacks));

        return 1f;
    }

    /// <summary>读当前活动歌（0 = 没在唱）。</summary>
    public static int SongOf(in PlannerState state) => GaugeOf(state, PlanGaugeField.ActiveSong);

    /// <summary>读一个量谱字段；不存在返回 0（判"存不存在"请用 <see cref="PlannerState.TryGetGauge"/>）。</summary>
    public static int GaugeOf(in PlannerState state, PlanGaugeField field) =>
        state.TryGetGauge(field, out var value) ? value : 0;

    /// <summary>
    /// 判断一个量谱前提。**读到未知一律判不合法**：拿"不知道"去证明"这一发现在能打"，
    /// 就是把猜测当证据；宁可少一条分支，不可多一条假分支。
    /// </summary>
    public static bool Satisfies(in PlannerState state, in GeneratedFactCondition condition)
    {
        switch (condition.Kind)
        {
            case "owns-status":
                return OwnsStatus(state, condition.StatusId);
            case "owns-any-status":
                return OwnsStatus(state, condition.StatusId);
            case "gauge-at-least":
                return TryReadConditionField(state, condition.Field, out var atLeast) && atLeast >= condition.Value;
            case "gauge-equals":
                return TryReadConditionField(state, condition.Field, out var equals) && equals == condition.Value;
            default:
                // 认不出的前提**不能**当成"满足"：那会凭空放宽域。
                throw new InvalidOperationException($"The facts table declares an unknown precondition kind '{condition.Kind}'.");
        }
    }

    private static bool OwnsStatus(in PlannerState state, uint statusId)
    {
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (slot.StatusId == statusId && slot.Stamp.IsKnown)
                return true;
        }

        return false;
    }

    // 条件里的字段名是事实表的字符串；派生字段（coda-count）在这里算，不占状态槽位。
    private static bool TryReadConditionField(in PlannerState state, string field, out int value)
    {
        switch (field)
        {
            case "soul-voice":
                return TryReadGauge(state, PlanGaugeField.SoulVoice, out value);
            case "repertoire":
                return TryReadGauge(state, PlanGaugeField.Repertoire, out value);
            case "active-song":
                return TryReadGauge(state, PlanGaugeField.ActiveSong, out value);
            case "song-remaining":
                return TryReadGauge(state, PlanGaugeField.SongRemainingMs, out value);
            case "coda-count":
                // 派生字段：三种尾声里持有几种。
                value = CodaCountOf(state);
                return true;
            default:
                value = 0;
                return false;
        }
    }

    private static bool TryReadGauge(in PlannerState state, PlanGaugeField field, out int value)
    {
        if (!state.TryGetGauge(field, out value))
            return false;

        // 未知值不得参与硬判定：宁可判不合法。
        var index = state.IndexOfGaugeField(field);
        return index >= 0 && state.GaugeSlots[index].Stamp.IsKnown;
    }

    /// <summary>尾声种类数（0..3）。派生量，不占状态槽位。</summary>
    public static int CodaCountOf(in PlannerState state) =>
        (GaugeOf(state, PlanGaugeField.CodaMage) != 0 ? 1 : 0)
        + (GaugeOf(state, PlanGaugeField.CodaArmy) != 0 ? 1 : 0)
        + (GaugeOf(state, PlanGaugeField.CodaWanderer) != 0 ? 1 : 0);

    /// <summary>
    /// 唱一首新歌。**唱歌同时给这首歌的尾声**（官方词条），并清空诗心与歌计时。
    ///
    /// <para>
    /// Muse 的结算必须**先于**改歌：它读的是换歌**之前**那一瞬的诗心，
    /// 顺序反过来就只能读到已经归零的那份，第 ① 条出口于是永远不触发。
    /// </para>
    /// </summary>
    public static void SingSong(ref PlannerState state, int song, long nowMs)
    {
        // **歌的值是量谱枚举（1/2/3），不是动作 id（114/116/3559）。**
        // 这两个数是不同的东西：一个是"现在在唱哪首"，一个是"用哪个技能唱它"。
        // 传错了不会崩——它只会让所有 `== SongArmysPaeon` 的判断永远为假，
        // 于是 Muse 永不发放、完美音调永远不合法，而每条断言都还在绿。
        // 认不出的值必须当场抛，不能当成"唱了一首不认识的歌"。
        if (song != SongMagesBallad && song != SongArmysPaeon && song != SongWanderersMinuet)
        {
            throw new ArgumentOutOfRangeException(
                nameof(song),
                song,
                "A song must be the gauge enum value; passing an action id here silently disables every song rule.");
        }
        // ① 军神 → 贤者/放浪神：按换歌前的诗心发 Muse（读旧值，写新值）。
        var previousSong = SongOf(state);
        if (previousSong == SongArmysPaeon && (song == SongMagesBallad || song == SongWanderersMinuet))
            GrantMuse(ref state, GaugeOf(state, PlanGaugeField.Repertoire), nowMs);

        // ② 身上有 Ethos → 也发 Muse，并把 Ethos 用掉。两条同时成立取层数多的那份。
        var ethosStacks = GaugeOf(state, PlanGaugeField.EthosStacks);
        var ethosRemaining = GaugeOf(state, PlanGaugeField.EthosRemainingMs);
        if (ethosRemaining > 0 && ethosStacks > 0)
        {
            var museStacks = GaugeOf(state, PlanGaugeField.MuseStacks);
            var museRemaining = GaugeOf(state, PlanGaugeField.MuseRemainingMs);
            var current = museRemaining > 0 ? museStacks : 0;
            GrantMuse(ref state, Math.Max(current, ethosStacks), nowMs);
            SetUnknownable(ref state, PlanGaugeField.EthosStacks, 0, nowMs + 1);
            SetUnknownable(ref state, PlanGaugeField.EthosRemainingMs, 0, nowMs + 1);
        }

        state.SetGauge(PlanGaugeField.ActiveSong, song, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        state.SetGauge(PlanGaugeField.SongRemainingMs, (int)Facts.SongDurationMs, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        state.SetGauge(PlanGaugeField.Repertoire, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);

        // 尾声：已经在身上就不再加一条。
        var codaField = song switch
        {
            _ when song == SongMagesBallad => PlanGaugeField.CodaMage,
            _ when song == SongArmysPaeon => PlanGaugeField.CodaArmy,
            _ when song == SongWanderersMinuet => PlanGaugeField.CodaWanderer,
            _ => PlanGaugeField.None
        };
        if (codaField != PlanGaugeField.None)
            state.SetGauge(codaField, 1, PlannerClock.UnknownMs, PlanFactStamp.Applied);
    }

    /// <summary>发军神的加护：层数上限 4，时长 10 秒。层数 &lt;= 0 时什么都不做。</summary>
    public static void GrantMuse(ref PlannerState state, int stacks, long nowMs)
    {
        if (stacks <= 0)
            return;

        var clamped = Math.Min(stacks, Facts.MuseMaxStacks);
        state.SetGauge(PlanGaugeField.MuseStacks, clamped, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        state.SetGauge(PlanGaugeField.MuseRemainingMs, (int)Facts.MuseDurationMs, PlannerClock.UnknownMs, PlanFactStamp.Applied);
    }

    /// <summary>
    /// 获得诗心（并同步灵魂之声）。**到上限时没有"获得"，灵魂之声也不加**——
    /// 满层判定在真机上同样是浪费。
    /// </summary>
    public static void GrantRepertoire(ref PlannerState state, int stacks, long nowMs)
    {
        if (stacks <= 0)
            return;

        var song = SongOf(state);
        var max = MaxRepertoireFor(song);
        var current = GaugeOf(state, PlanGaugeField.Repertoire);
        var next = Math.Clamp(current + stacks, 0, Math.Max(0, max));
        var gained = next - current;
        if (gained <= 0)
            return;

        state.SetGauge(PlanGaugeField.Repertoire, next, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        var soulVoice = GaugeOf(state, PlanGaugeField.SoulVoice);
        var nextSoulVoice = Math.Clamp(soulVoice + (SoulVoicePerRepertoire * gained), 0, MaxSoulVoice);
        state.SetGauge(PlanGaugeField.SoulVoice, nextSoulVoice, PlannerClock.UnknownMs, PlanFactStamp.Applied);
    }

    /// <summary>消耗诗心（完美音调吃掉 4 层），不返还灵魂之声。</summary>
    public static void ConsumeRepertoire(ref PlannerState state, int stacks, long nowMs)
    {
        var song = SongOf(state);
        var max = MaxRepertoireFor(song);
        var current = GaugeOf(state, PlanGaugeField.Repertoire);
        var next = Math.Clamp(current + stacks, 0, Math.Max(0, max));
        state.SetGauge(PlanGaugeField.Repertoire, next, PlannerClock.UnknownMs, PlanFactStamp.Applied);
    }

    /// <summary>
    /// 歌自然到期。**军神到期且身上还有诗心 → 存成 Ethos（30 秒），但绝不发 Muse。**
    ///
    /// <para>
    /// 这是第 ② 条出口，与 <see cref="SingSong"/> 里的第 ① 条是不同的两件事：
    /// 到期只是把层数**存起来**等下一次切歌用，当场没有加速。
    /// </para>
    /// </summary>
    public static void ExpireSong(ref PlannerState state, long nowMs)
    {
        var song = SongOf(state);
        var repertoire = GaugeOf(state, PlanGaugeField.Repertoire);

        if (song == SongArmysPaeon && repertoire > 0)
        {
            var stacks = Math.Min(repertoire, Facts.MuseMaxStacks);
            state.SetGauge(PlanGaugeField.EthosStacks, stacks, PlannerClock.UnknownMs, PlanFactStamp.Applied);
            state.SetGauge(PlanGaugeField.EthosRemainingMs, (int)Facts.EthosDurationMs, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        }

        state.SetGauge(PlanGaugeField.ActiveSong, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        state.SetGauge(PlanGaugeField.SongRemainingMs, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        state.SetGauge(PlanGaugeField.Repertoire, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
    }

    // 写一个"立刻归零"的量：到期时刻设成刚过去，避免留一个"还活着"的假读法。
    private static void SetUnknownable(ref PlannerState state, PlanGaugeField field, int value, long expiresAtMs) =>
        state.SetGauge(field, value, expiresAtMs, PlanFactStamp.Applied);
}
