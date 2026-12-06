using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>诗人的量谱机制：歌、诗心、灵魂之声、军神的加护与遗志、尾声。</summary>
/// <para>数值一律读 <see cref="GeneratedFacts.Gauge"/>；规则对着世界侧实现写（<c>test/AEAssist4.Simulation/BardGaugeModel.cs</c>），
/// 同一条规则只能有一份算术——对账会逐字段比两边的输出。</para>
/// <para>两条 78 级特性的出口必须分开：① 军神还在唱时切走 → 按换歌前的诗心层数发 Muse（10 秒）；② 军神自然到期 → 只把诗心存成 Ethos（30 秒），不发 Muse。
/// 合成一条会写出真机上不存在的「到期后自动获得加速」，而两者的可观测差别只在到期之后那一刻有没有加速。</para>
public static class BardMechanics
{
    private static readonly GeneratedGauge Facts = GeneratedFacts.Gauge;
    // 歌的量谱枚举值，来自 `BardSong`（None=0 / 贤者=1 / 军神=2 / 放浪神=3）。不是 `GeneratedFacts.Gauge` 里那三个「诗心上限」（0/4/3）——
    // 名字长得像歌名，误用不会抛：`== SongArmysPaeon` 永远为假，于是 Muse 永不发放、完美音调永不合法，而断言全绿。

    /// <summary>贤者歌的量谱枚举值（1）。</summary>
    public const int SongMagesBallad = (int)BardSong.MagesBallad;

    /// <summary>军神歌的量谱枚举值（2）。</summary>
    public const int SongArmysPaeon = (int)BardSong.ArmysPaeon;

    /// <summary>放浪神歌的量谱枚举值（3）。</summary>
    public const int SongWanderersMinuet = (int)BardSong.WanderersMinuet;

    /// <summary>诗心上限：放浪神 3、军神 4、贤者 0（贤者不给层数，效果是即时减复唱）。</summary>
    public static int MaxRepertoireFor(int song)
    {
        // 三个上限读事实表（`RepertoireMax*`）；写第二份字面量就多一个真相。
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

    /// <summary>诗心节拍的周期长度。只用于对齐世界的读数：裁决用独立伯努利（见 <see cref="ProcPermille"/>），节拍本身不参与判定。</summary>
    public static int ProcCycleLength => Facts.ProcCycleLength;

    /// <summary>一个周期里成功几次。同上：只剩对齐用途，不参与裁决。</summary>
    public static int ProcSuccessesPerCycle => Facts.ProcSuccessesPerCycle;

    /// <summary>每个诗心判定成功的千分比概率（80 % ⇒ 800）。</summary>
    /// <para>这是概率，不是节拍：写成「每 5 次给前 4 次」的固定网格均值对，方差与连击长度全错。只有独立伯努利裁决才让这个数回到字面上的意思。</para>
    public static int ProcPermille => (int)Math.Round(Facts.SongProcPerTick * 1_000d, MidpointRounding.AwayFromZero);

    /// <summary>军神加护的速度乘数（1 − 1%/2%/4%/12%，按层数）：0.88 表示 12% 加速。只认 Muse，不认 Ethos。</summary>
    /// <para>曲线是 1/2/4/12 而不是每层 3%；下标是 <c>层数 − 1</c>，与 <c>BardGaugeFacts.MuseSpeedPercentFor</c> 逐位一致。
    /// 用 <c>[层数]</c> 取下标会每一档都读到下一档的值（1 层拿 2%、3 层拿 12%），症状是加速整体偏强一点点，单层断言看不出来。</para>
    public static float MuseSpeedMultiplier(int museStacks)
    {
        if (museStacks <= 0)
            return 1f;
        var clamped = Math.Min(museStacks, Facts.MuseMaxStacks);
        var percent = Facts.MuseSpeedPercentByStack[clamped - 1];
        return 1f - (percent / 100f);
    }

    /// <summary>动作速度乘数：军神在唱且身上有诗心 → 4%/层；否则看 Muse。两者不会同时生效（Muse 只在离开军神之后才有），所以是取舍而不是叠加。</summary>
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

    /// <summary>施放动作改量谱前的量谱条件快照：仅提取条件判定会读到的标量，取代 7 KB 的整份 <see cref="PlannerState"/> 拷贝。</summary>
    public readonly record struct CastConditionSnapshot(
        int SoulVoice,
        int Repertoire,
        int ActiveSong,
        int SongRemainingMs,
        byte CodaCount,
        byte KnownMask)
    {
        private const byte MaskSoulVoice = 1 << 0;
        private const byte MaskRepertoire = 1 << 1;
        private const byte MaskActiveSong = 1 << 2;
        private const byte MaskSongRemainingMs = 1 << 3;

        /// <summary>在改量谱之前捕获量谱条件的标量快照。</summary>
        public static CastConditionSnapshot Capture(in PlannerState state)
        {
            byte mask = 0;
            if (TryReadGauge(in state, PlanGaugeField.SoulVoice, out var soulVoice))
                mask |= MaskSoulVoice;
            if (TryReadGauge(in state, PlanGaugeField.Repertoire, out var repertoire))
                mask |= MaskRepertoire;
            if (TryReadGauge(in state, PlanGaugeField.ActiveSong, out var activeSong))
                mask |= MaskActiveSong;
            if (TryReadGauge(in state, PlanGaugeField.SongRemainingMs, out var songRemainingMs))
                mask |= MaskSongRemainingMs;

            return new CastConditionSnapshot(
                soulVoice,
                repertoire,
                activeSong,
                songRemainingMs,
                (byte)CodaCountOf(in state),
                mask);
        }

        /// <summary>按事实表字段名读取快照里的量谱值；字段未知返回 false。</summary>
        public bool TryReadField(string field, out int value)
        {
            switch (field)
            {
                case "soul-voice":
                    value = SoulVoice;
                    return (KnownMask & MaskSoulVoice) != 0;
                case "repertoire":
                    value = Repertoire;
                    return (KnownMask & MaskRepertoire) != 0;
                case "active-song":
                    value = ActiveSong;
                    return (KnownMask & MaskActiveSong) != 0;
                case "song-remaining":
                    value = SongRemainingMs;
                    return (KnownMask & MaskSongRemainingMs) != 0;
                case "coda-count":
                    value = CodaCount;
                    return true;
                default:
                    value = 0;
                    return false;
            }
        }
    }

    /// <summary>判断一个量谱/状态前提；量谱字段读自改量谱前的 <paramref name="gaugeSnapshot"/>，状态表读自 <paramref name="state"/>。</summary>
    public static bool Satisfies(
        in PlannerState state,
        in CastConditionSnapshot gaugeSnapshot,
        in GeneratedFactCondition condition)
    {
        switch (condition.Kind)
        {
            case "owns-status":
                return OwnsStatus(in state, condition.StatusId);
            case "owns-any-status":
                return OwnsStatus(in state, condition.StatusId) || OwnsStatus(in state, (uint)condition.Value);
            case "gauge-at-least":
                return gaugeSnapshot.TryReadField(condition.Field, out var atLeast) && atLeast >= condition.Value;
            case "gauge-equals":
                return gaugeSnapshot.TryReadField(condition.Field, out var equals) && equals == condition.Value;
            case "gauge-not-equals":
                return gaugeSnapshot.TryReadField(condition.Field, out var notEquals) && notEquals != condition.Value;
            default:
                throw new InvalidOperationException($"The facts table declares an unknown precondition kind '{condition.Kind}'.");
        }
    }

    /// <summary>判断一个量谱前提；读到未知一律判不合法——拿「不知道」去证明「现在能打」就是把猜测当证据。</summary>
    public static bool Satisfies(in PlannerState state, in GeneratedFactCondition condition)
    {
        switch (condition.Kind)
        {
            case "owns-status":
                return OwnsStatus(state, condition.StatusId);
            case "owns-any-status":
                // 二选一：两条里任意一条在身即可，第二个 id 在 `Value` 里（事实表写作 `owns-any-status` + `statusId` + `value`）。
                // 只判 `StatusId` 会把辉煌箭的前提收窄成「必须有鹰眼」：纷乱箭（128）自己就能让辉煌箭可打，
                // 内核在只有 128 时判它不合法 ⇒ 搜索永远不会规划「纷乱箭 → 辉煌箭」这一对，段数加成恒 0。
                // 与奖励模型的分段修正（`BardHitScalings`）是两件事：那个让「3 段」值钱，这个让「能打」成立。
                return OwnsStatus(state, condition.StatusId) || OwnsStatus(state, (uint)condition.Value);
            case "gauge-at-least":
                return TryReadConditionField(state, condition.Field, out var atLeast) && atLeast >= condition.Value;
            case "gauge-equals":
                return TryReadConditionField(state, condition.Field, out var equals) && equals == condition.Value;
            case "gauge-not-equals":
                // `empyreal-arrow` 的「诗心 +1」条件是「当前战歌不是军神」；缺这一格会走进 default 抛异常，而那条异常会从 `Apply` 里穿出去。
                return TryReadConditionField(state, condition.Field, out var notEquals) && notEquals != condition.Value;
            default:
                // 认不出的前提不能当成"满足"：那会凭空放宽域。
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

    /// <summary>唱一首新歌：同时给这首歌的尾声（官方词条），并清空诗心与歌计时。</summary>
    /// <para>Muse 的结算必须先于改歌：它读的是换歌之前那一瞬的诗心，顺序反过来就只能读到已经归零的那份，第 ① 条出口于是永远不触发。</para>
    public static void SingSong(ref PlannerState state, int song, long nowMs)
    {
        // 歌的值是量谱枚举（1/2/3），不是动作 id（114/116/3559）。传错了不会崩，只会让所有 `== SongArmysPaeon` 判假，
        // 于是 Muse 永不发放、完美音调永远不合法，而每条断言都还在绿。认不出的值必须当场抛。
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

    /// <summary>获得诗心事件：满层仍给灵魂之声；贤者不存层数而即时减少碎心箭组复唱。自然判定与九天连箭共用这一入口。</summary>
    public static void GrantRepertoire(ref PlannerState state, int stacks, long nowMs)
    {
        if (stacks <= 0)
            return;

        var song = SongOf(state);
        if (song == 0)
            return;
        var max = MaxRepertoireFor(song);
        var current = GaugeOf(state, PlanGaugeField.Repertoire);
        var next = Math.Clamp(current + stacks, 0, Math.Max(0, max));
        state.SetGauge(PlanGaugeField.Repertoire, next, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        var soulVoice = GaugeOf(state, PlanGaugeField.SoulVoice);
        var nextSoulVoice = Math.Clamp(soulVoice + (SoulVoicePerRepertoire * stacks), 0, MaxSoulVoice);
        state.SetGauge(PlanGaugeField.SoulVoice, nextSoulVoice, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        if (song == SongMagesBallad)
            AdvanceRecastGroup(ref state, Facts.BalladRecastGroup, Facts.BalladRecastReductionMs * stacks, nowMs);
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

    // ── 状态施加与消耗 ───────────────────────────────────────────────────
    // `BardActionSpec.AppliedStatuses` 必须真正写进状态：只拷进规格而不消费，`SelfStatuses` 与 `Enemies[].Statuses` 全仓零写入点，
    // 于是 5 条 `owns-*` 门控的动作永久非法、DoT 收益恒为 0（`PassiveValueOver` 扫的是敌人状态表），而所有断言仍然是绿的。

    /// <summary>一个动作要不要施加某条状态：proc 裁决 → 声明条件 → <c>RefreshOnly</c>，判据逐条对齐世界侧（<c>SimulatedCombatWorld.ShouldApplyStatus</c>）。</summary>
    /// <para><c>RefreshOnly</c> 是「该状态已经挂着才刷新」（伶牙俐齿只续已有的 DoT）；少了这一条它会凭空挂上两条 DoT，而它的整个价值就在「不重铺、只续期」。</para>
    /// <para>proc 裁决从外面传进来（<paramref name="procAllowed"/>），本函数不掷骰：它拿不到 seed，也不该拿。判定在 <see cref="JudgeProcForStatus"/>；
    /// 裁决当入参也保证「预检」与「施加」不可能各抽一次骰子。</para>
    public static bool ShouldApplyStatus(
        in PlannerState state,
        in GeneratedFactAppliedStatus status,
        bool procAllowed,
        PlanTargetId target)
    {
        // ① proc 裁决（鹰眼：这一发给不给——由世界裁决，见 `JudgeProcForStatus`）。
        if (!procAllowed)
            return false;

        // ② 声明条件（爆裂箭的"灵魂之声 ≥ 80"）。
        if (status.Condition is { } condition && !Satisfies(state, condition))
            return false;

        // ③ RefreshOnly：目标身上已经有这条状态才施加/刷新。
        if (status.RefreshOnly)
        {
            var existing = status.Side == StatusSideSelf
                ? IndexOfSelfStatus(state, status.StatusId)
                : IndexOfEnemyStatus(state, target, status.StatusId);
            if (existing < 0)
                return false;
        }

        return true;
    }

    /// <summary>同 <see cref="ShouldApplyStatus(in PlannerState, in GeneratedFactAppliedStatus, bool, PlanTargetId)"/>，但量谱条件读改量谱前的轻量快照。</summary>
    public static bool ShouldApplyStatus(
        in PlannerState state,
        in CastConditionSnapshot gaugeSnapshot,
        in GeneratedFactAppliedStatus status,
        bool procAllowed,
        PlanTargetId target)
    {
        if (!procAllowed)
            return false;

        if (status.Condition is { } condition && !Satisfies(in state, in gaugeSnapshot, in condition))
            return false;

        if (status.RefreshOnly)
        {
            var existing = status.Side == StatusSideSelf
                ? IndexOfSelfStatus(in state, status.StatusId)
                : IndexOfEnemyStatus(in state, target, status.StatusId);
            if (existing < 0)
                return false;
        }

        return true;
    }

    /// <summary>一次提交里一条状态的 proc 裁决：返回「这条要不要挂」；需要随机而 <paramref name="emitter"/> 给不出裁决时置 <see cref="PlanEventEmitter.Stopped"/>。</summary>
    /// <para>键 = (HawksEye 接缝, 生效时刻, 这个动作自己的第几次提交)。绝对时刻让「改推进粒度」不改运气；动作自己的序号让「多打一发别的技能」不改这一发的运气
    /// （真机上每个技能各有一条独立判定，用一个全局序号就会串）；接缝区分诗心与鹰眼，否则两条判定会在同一毫秒上撞车。</para>
    /// <para><paramref name="status"/>.ProcPermille 为 0 时不请求裁决：请求一个 0% 的分布只会让 Explicit 档误以为「这里缺输入」。</para>
    public static bool JudgeProcForStatus(
        in GeneratedFactAppliedStatus status,
        long effectiveAtMs,
        int useOrdinal,
        ref PlanEventEmitter emitter)
    {
        if (status.ProcPermille <= 0)
            return true;

        var key = new PlanRandomKey(PlanRandomSource.HawksEye, effectiveAtMs, useOrdinal);
        var request = PlanRandomRequest.Bernoulli(key, status.ProcPermille);
        if (!emitter.TryJudge(request, out var outcome))
        {
            emitter.StopForRandom(request);
            return false;
        }

        return outcome.Granted;
    }

    /// <summary>施加一条状态；<paramref name="side"/> 是 <c>"self"</c> 或 <c>"target"</c>。容量不足时返回 false，由调用方决定怎么办。</summary>
    /// <para>DoT 走 <see cref="PlanStatusSlot.RefreshDotUntil"/>：它在同一时刻写到期与锁定快照，于是「刷新了但快照没重拍」与「快照重拍了但到期没动」都不会发生。
    /// 非 DoT 走 <see cref="PlanStatusSlot.RefreshUntil"/>，快照保持未锁定——「这个状态不跳伤害」与「这是 DoT 但面板读不到」必须能分开。</para>
    /// <para>静默丢一条状态会让动作报成功而效果不发生，所以容量不足就失败（与世界的「状态表满了，挂不上」同口径）。</para>
    public static bool TryApplyStatus(
        ref PlannerState state,
        in GeneratedFactAppliedStatus status,
        long effectiveAtMs,
        PlanTargetId target,
        in PlanStatusBonus bonus)
    {
        var duration = status.DurationMs > 0 ? status.DurationMs : Facts.DotDurationMs;
        var expiresAt = effectiveAtMs + duration;
        var stacks = StacksOf(state, status);

        if (status.Side == StatusSideSelf)
        {
            var index = IndexOfSelfStatus(state, status.StatusId);
            if (index < 0)
            {
                // 先回收已经到期的那一格，再考虑增长。只按 `SelfStatusCount++` 往后开新格等于把表当成只增不减：
                // 累计挂过 16 条不同状态之后表就「满」了，再挂任何新状态都返回 false，而调用方把它读成「这一发失败了」。
                // 世界侧的状态表是紧凑的（到期即移除、后续整体前移），这里按同一语义回收。
                for (var candidate = 0; candidate < state.SelfStatusCount; candidate++)
                {
                    if (state.SelfStatuses[candidate].IsUsed)
                        continue;
                    index = candidate;
                    break;
                }

                if (index < 0)
                {
                    if (state.SelfStatusCount >= PlanCapacity.SelfStatuses)
                        return false;
                    index = state.SelfStatusCount++;
                }

                state.SelfStatuses[index].StatusId = status.StatusId;
                state.SelfStatuses[index].Stamp = PlanFactStamp.Unknown;
            }

            var slot = state.SelfStatuses[index];
            if (status.PotencyPerTick > 0f)
            {
                slot.RefreshDotUntil(expiresAt, stacks, PlanFactStamp.Applied, effectiveAtMs,
                    bonus.DamageMultiplierMilli, bonus.CriticalHitRateMilli, bonus.CriticalHitMultiplierMilli,
                    bonus.DirectHitRateMilli, bonus.DirectHitMultiplierMilli);
            }
            else
            {
                slot.RefreshUntil(expiresAt, stacks, PlanFactStamp.Applied);
            }

            state.SelfStatuses[index] = slot;
            return true;
        }

        var enemyIndex = state.IndexOfEnemy(target);
        if (enemyIndex < 0)
            return false;

        var statusIndex = IndexOfEnemyStatus(state, target, status.StatusId);
        if (statusIndex < 0)
        {
            for (var candidate = 0; candidate < PlanCapacity.EnemyStatusesPerEnemy; candidate++)
            {
                if (state.Enemies[enemyIndex].Statuses[candidate].IsUsed)
                    continue;
                statusIndex = candidate;
                break;
            }

            if (statusIndex < 0)
                return false;
            state.Enemies[enemyIndex].Statuses[statusIndex].StatusId = status.StatusId;
        }

        var enemySlot = state.Enemies[enemyIndex].Statuses[statusIndex];
        if (status.PotencyPerTick > 0f)
        {
            enemySlot.RefreshDotUntil(expiresAt, stacks, PlanFactStamp.Applied, effectiveAtMs,
                bonus.DamageMultiplierMilli, bonus.CriticalHitRateMilli, bonus.CriticalHitMultiplierMilli,
                bonus.DirectHitRateMilli, bonus.DirectHitMultiplierMilli);
        }
        else
        {
            enemySlot.RefreshUntil(expiresAt, stacks, PlanFactStamp.Applied);
        }

        state.Enemies[enemyIndex].Statuses[statusIndex] = enemySlot;
        return true;
    }

    /// <summary>移除外加的一条自身状态（辉煌箭吃鹰眼与纷乱箭）。</summary>
    public static void ConsumeSelfStatus(ref PlannerState state, uint statusId)
    {
        var index = IndexOfSelfStatus(state, statusId);
        if (index >= 0)
            state.SelfStatuses[index].Expire();
    }

    /// <summary>自己身上的某个状态是否挂着（施加者只管自己，这个内核里施加者恒为玩家）。</summary>
    public static int IndexOfSelfStatus(in PlannerState state, uint statusId)
    {
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            if (state.SelfStatuses[index].StatusId == statusId && state.SelfStatuses[index].Stamp.IsKnown)
                return index;
        }

        return -1;
    }

    // 敌人身上的某个状态的下标；-1 = 没挂。
    private static int IndexOfEnemyStatus(in PlannerState state, PlanTargetId target, uint statusId)
    {
        var enemyIndex = state.IndexOfEnemy(target);
        if (enemyIndex < 0)
            return -1;

        for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
        {
            var slot = state.Enemies[enemyIndex].Statuses[index];
            if (slot.StatusId == statusId && slot.Stamp.IsKnown)
                return index;
        }

        return -1;
    }

    // 层数：可以从量谱取（光明神的最终乐章按尾声种类数给层数）。读不到时按 1 层，与世界的 `WithGaugeStacks` 同口径。
    private static byte StacksOf(in PlannerState state, in GeneratedFactAppliedStatus status)
    {
        if (status.StacksFromGauge is null or "none" || status.StacksFromGauge.Length == 0)
            return (byte)Math.Clamp(status.Stacks <= 0 ? 1 : status.Stacks, 1, byte.MaxValue);

        if (status.StacksFromGauge == "coda-count")
            return (byte)Math.Clamp(CodaCountOf(state), 1, byte.MaxValue);

        return (byte)Math.Clamp(status.Stacks <= 0 ? 1 : status.Stacks, 1, byte.MaxValue);
    }

    /// <summary>施加 DoT 那一刻锁进快照的那组面板数（千分比）。</summary>
    public readonly record struct PlanStatusBonus(
        int DamageMultiplierMilli,
        int CriticalHitRateMilli,
        int CriticalHitMultiplierMilli,
        int DirectHitRateMilli,
        int DirectHitMultiplierMilli)
    {
        /// <summary>在某个生效时刻锁定的面板数（千分比）。</summary>
        /// <para>与世界侧 <c>SimulatedCombatWorld.Damage.cs</c> 的 <c>RuntimeFor</c> 同口径：增伤倍率 = 自身所有增益的乘积 × 队伍支援窗系数 ×（此刻药水是否挂着 ? 1.10 : 1），
        /// 发动率 = 绝对暴击/直击率（含裸装基准），倍率 = 1.4 / 1.25。必须带 <paramref name="state"/>，否则看不见身上任何一条增益。</para>
        /// <para>那几条倍率在 <see cref="BardDamageModifiers"/> 与 <see cref="BardRateModifiers"/> 里（与 <c>SimulatedActionSpec</c> 必须逐位一致），
        /// 不能以「没进 facts.json」为由跳过。药水（状态 49，×1.10）是运行时事实而不是规划状态字段：facts.json 只导动作不导道具状态，49 进不了
        /// <see cref="PlannerState.SelfStatuses"/>，所以由 <paramref name="potionActive"/> 显式带进来，且只对「此刻」传 true——到期时刻与 T+45 的倍率不能假设药水还在。</para>
        public static PlanStatusBonus At(
            in PlannerState state, long effectiveAtMs, PlanPartyProfile? partyProfile = null, bool potionActive = false)
        {
            var multiplier = BardDamageModifiers.ProductAt(in state, effectiveAtMs)
                             * (partyProfile ?? PlanPartyProfile.Baseline).PlayerDamageFactorAt(effectiveAtMs);
            if (potionActive)
                multiplier *= BardDamageModifiers.PotionMultiplier;

            BardRateModifiers.RatesAt(in state, effectiveAtMs, out var criticalRate, out var directRate);

            return new PlanStatusBonus(
                DamageMultiplierMilli: ToMilli(multiplier),
                CriticalHitRateMilli: ToMilli(criticalRate),
                CriticalHitMultiplierMilli: ToMilli(BardRateModifiers.CriticalMultiplier),
                DirectHitRateMilli: ToMilli(directRate),
                DirectHitMultiplierMilli: ToMilli(BardRateModifiers.DirectMultiplier));
        }

        // 千分比向上取整（`AwayFromZero`）而不是截断：1.1500 与 1.1499 在截断下会掉到 1149，而世界侧那一发确实是 1.15 倍。
        private static int ToMilli(float value) =>
            (int)MathF.Round(value * BardRewardModel.MilliScale, MidpointRounding.AwayFromZero);
    }

    /// <summary>歌自然到期：军神到期且身上还有诗心 → 存成 Ethos（30 秒），但绝不发 Muse。</summary>
    /// <para>这是第 ② 条出口，与 <see cref="SingSong"/> 里的第 ① 条不同：到期只把层数存起来等下一次切歌用，当场没有加速。</para>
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

        // 歌自己的 3 秒计时器随歌一起归零（下一次唱歌从 0 起算）。全局相位不归零——世界侧 `SimulatedProcSampler` 跨歌累计，归零会让两边的诗心曲线在第二首歌上错开一拍。
    }

    /// <summary>状态声明的 <c>Side</c> 取值：挂在自己身上。</summary>
    public const string StatusSideSelf = "self";

    /// <summary>状态声明的 <c>Side</c> 取值：挂到目标（敌人）身上。</summary>
    public const string StatusSideTarget = "target";

    /// <summary>一次动作生效之后推进义务：动作义务按生效时刻判、目标面义务按落点判、触发要求按窗口判。</summary>
    /// <para>集中成一个入口，是因为「一次动作生效了」对三种义务都是同一个时刻、同一份状态；分别调三个求值器等于让「什么时候推进义务」变成三处要记得写的地方，漏一处就有一类义务永远不动。</para>
    /// <para>效果义务这里不推进：整段窗口覆盖要调用方逐段喂两个绝对时刻，内核拿不到那份数据，不猜。</para>
    public static void AdvanceObligations(
        ref PlannerState state,
        int actionId,
        long effectiveAtMs,
        long nowMs,
        PlanTargetId landedOn = default)
    {
        if (state.ObligationCount == 0)
            return;

        // ① 动作义务：判生效时刻。
        PlanObligationEvaluator.AdvanceActionObligation(
            ref state, actionId, effectiveAtMs, PlanFactStamp.Applied);

        // ①' 目标面义务：判「这一发有没有落在敌对目标身上」。与 ① 分开求值——压成一条会让一发自我 buff 把目标面的次数加一。
        PlanObligationEvaluator.AdvanceTargetObligation(
            ref state, landedOn, effectiveAtMs, PlanFactStamp.Applied);

        //    条件由状态本身回答不了（那是职业/场景知识），所以内核只推进「条件恒成立」的那一类：
        //    `PlanTriggerCondition.Always` 的语义是「这条义务的条件由外部宣布已成立」，而不是「内核认为它成立」。
        PlanObligationEvaluator.AdvanceTriggerRequirement(
            ref state, actionId, nowMs, PlanFactStamp.Applied, PlanTriggerCondition.Never);

        // ③ 把已经错过窗口的义务标出来——它是不可行证据的来源。
        state.MarkMissedObligations();
    }
    // ── 时间推进：量谱侧的到期、判定与复唱恢复 ────────────────────────────
    // `SongRemainingMs` 必须被减：只写不减会让歌永不结束——`ExpireSong` 不可达、Ethos 不可达、换歌规则全部失效，而所有断言仍然是绿的。

    /// <summary>把量谱推进到 <paramref name="toMs"/>：按到期时刻切段，每段里结算加护/遗志到期、诗心判定、歌到期、复唱恢复。推进是幂等的（<c>toMs &lt;= NowMs</c> 什么都不做）。</summary>
    /// <para>必须切段而不是一次性减掉整段：区间里可能有 n 个 3 秒判定边界、加护到期可能落在区间中间、歌到期之后就不该再判定；
    /// 压平在读数上只表现为资源少一点，看不出是哪一条错了。</para>
    public static void AdvanceTo(ref PlannerState state, long toMs)
    {
        var emitter = new PlanEventEmitter(null, 0);
        AdvanceTo(ref state, toMs, ref emitter);
    }

    /// <summary>同上，但把这一段里真正落账的每一条变化发到 <paramref name="emitter"/>；sink 为 <c>null</c> 时行为与无参重载相同。</summary>
    /// <para>事件与收益必须是同一段切分的两种读法：切片边界由 <see cref="NextGaugeEventMs"/> 决定，跳伤由 <see cref="BardRewardModel.TryResolveTickWindow"/> 决定哪几跳落在这段里。
    /// 两处各写一遍边界算术，迟早出现「事件加起来不等于收益」，而那种对不上只能靠人肉发现。</para>
    public static void AdvanceTo(ref PlannerState state, long toMs, ref PlanEventEmitter emitter)
    {
        if (toMs <= state.NowMs)
            return;

        while (state.NowMs < toMs)
        {
            var next = NextGaugeEventMs(state, toMs);
            // 没有边界时直接走到底：切段只是为了让落在区间里的事件按序结算。
            ApplySlice(ref state, PlannerClock.IsKnown(next) ? next : toMs, ref emitter);
        }

        // 时间推过义务窗口末端必须标记为错过，避免时间推进路径上超期义务漏标。
        state.MarkMissedObligations();
    }

    /// <summary>区间 <c>(NowMs, toMs]</c> 里最近的一个量谱或状态事件时刻；没有就返回 <see cref="PlannerClock.UnknownMs"/>。</summary>
    /// <para>只报「即使什么都不按也会发生的事」：加护/遗志/歌/两侧状态的到期、诗心判定、复唱恢复一层。
    /// GCD / 动画锁 / 读条是「什么时候能按下一个键」，属于 <see cref="BardEventSchedule"/>，不在这里。</para>
    public static long NextGaugeEventMs(in PlannerState state, long toMs)
    {
        var now = state.NowMs;
        var earliest = PlannerClock.UnknownMs;

        void Offer(long dueAtMs)
        {
            if (!PlannerClock.IsKnown(dueAtMs) || dueAtMs <= now || dueAtMs > toMs)
                return;
            if (!PlannerClock.IsKnown(earliest) || dueAtMs < earliest)
                earliest = dueAtMs;
        }

        var museRemaining = GaugeOf(state, PlanGaugeField.MuseRemainingMs);
        if (museRemaining > 0)
            Offer(state.NowMs + museRemaining);

        var ethosRemaining = GaugeOf(state, PlanGaugeField.EthosRemainingMs);
        if (ethosRemaining > 0)
            Offer(state.NowMs + ethosRemaining);

        if (SongOf(state) != 0)
        {
            var songRemaining = GaugeOf(state, PlanGaugeField.SongRemainingMs);
            if (songRemaining > 0)
            {
                // 诗心判定挂在歌自己的 3 秒计时器上：边界是 3、6、…，严格早于歌时长（45 秒的歌有 14 个边界，45.0 秒那次是到期，不是判定）。
                var elapsed = Facts.SongDurationMs - songRemaining;
                var boundary = ((elapsed / Facts.SongProcIntervalMs) + 1) * Facts.SongProcIntervalMs;
                if (boundary < Facts.SongDurationMs)
                    Offer(state.NowMs + (boundary - elapsed));

                Offer(state.NowMs + songRemaining);
            }
        }

        for (var index = 0; index < state.RecastGroupCount; index++)
        {
            var slot = state.RecastGroups[index];
            if (slot.Charges >= slot.MaxCharges || !PlannerClock.IsKnown(slot.NextChargeAtMs))
                continue;
            Offer(slot.NextChargeAtMs);
        }

        // 自身状态与敌人身上状态的到期时刻（DoT 到期 = 少跳一次，自身 buff 到期 = 前提变假）。
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (slot.IsUsed && slot.HasKnownExpiry)
                Offer(slot.ExpiresAtMs);
        }

        for (var enemy = 0; enemy < state.EnemyCount; enemy++)
        {
            for (var slotIndex = 0; slotIndex < PlanCapacity.EnemyStatusesPerEnemy; slotIndex++)
            {
                var slot = state.Enemies[enemy].Statuses[slotIndex];
                if (slot.IsUsed && slot.HasKnownExpiry)
                    Offer(slot.ExpiresAtMs);
            }
        }

        return earliest;
    }

    // 推进到 `atMs`（一个量谱边界，或区间末尾），并结算恰好落在这一刻的事件。
    // 顺序是契约（`PlanEventOrder`）：复唱恢复(6) → 施加/判定 → buff 到期(8)。
    // 诗心判定必须用「这一段开始之前」的歌剩余：它要的是这一段里跨过了哪几个 3 秒边界，递减之后那个数已经变成段末值。
    private static void ApplySlice(ref PlannerState state, long atMs, ref PlanEventEmitter emitter)
    {
        var fromMs = state.NowMs;
        var delta = atMs - state.NowMs;
        if (delta <= 0)
            return;

        var songBefore = SongOf(state) != 0 ? GaugeOf(state, PlanGaugeField.SongRemainingMs) : 0;

        state.AdvanceTo(atMs);

        // 复唱恢复先结算：`PlanEventOrder` 里 ChargeRestored(6) 早于 BuffExpired(8)，而「本刻刚转好的那一层」要能被本刻的动作用掉。
        for (var index = 0; index < state.RecastGroupCount; index++)
            RestoreCharges(ref state.RecastGroups[index], atMs, ref emitter);

        // DoT 跳伤：边界算术只有一份（`BardRewardModel.TryResolveTickWindow`），于是「事件加起来等于收益」是结构保证，不是靠两处各写一遍再对账。
        EmitDotTicks(ref state, fromMs, atMs, ref emitter);

        // 诗心判定（歌自己的 3 秒计时器）。
        JudgeProcBoundaries(ref state, songBefore, delta, fromMs, ref emitter);

        // 加护/遗志/歌的计时按整段减掉；减到 0 的当场把层数清掉。
        ApplyTimerDelta(ref state, songBefore, delta);

        // 歌到期：结束歌、诗心归零；军神自然到期且身上还有诗心 → 存 Ethos（不发 Muse）。
        if (songBefore > 0 && songBefore <= delta)
            ExpireSong(ref state, atMs);

        // 状态到期排在 buff 到期那一格之后（同属 BuffExpired，没有先后可分）：到期的槽位整格清空，不留「剩余 0 但层数还在」的残值。
        ExpireStatuses(ref state, atMs, ref emitter);
    }

    /// <summary>把 <c>[fromMs, toMs]</c> 里落的每一跳 DoT 各发一条事件。</summary>
    /// <para>逐跳发而不是「这一段共跳了 N 次」发一条：跳伤的快照倍率与团队支援窗系数都是逐跳取值，压成一条之后「这一跳为什么值 12 那一跳为什么值 15」就再也读不出来。</para>
    private static void EmitDotTicks(ref PlannerState state, long fromMs, long toMs, ref PlanEventEmitter emitter)
    {
        if (!emitter.IsEnabled || toMs <= fromMs)
            return;

        for (var enemy = 0; enemy < state.EnemyCount; enemy++)
        {
            var identity = state.Enemies[enemy].Identity;
            for (var slotIndex = 0; slotIndex < PlanCapacity.EnemyStatusesPerEnemy; slotIndex++)
            {
                var slot = state.Enemies[enemy].Statuses[slotIndex];
                if (!slot.IsUsed)
                    continue;
                if (!BardRewardModel.TryGetDotPotency(slot.StatusId, out var tickPotency))
                    continue;
                if (!BardRewardModel.TryResolveTickWindow(slot, fromMs, toMs, out var firstTick, out var lastTick, out var multiplier))
                    continue;

                for (var tick = firstTick; tick <= lastTick; tick++)
                {
                    var tickAtMs = BardRewardModel.TickAtMs(tick);
                    emitter.Emit(
                        PlanEventOrder.Key(tickAtMs, PlanEventKind.DotTick, enemy * PlanCapacity.EnemyStatusesPerEnemy + slotIndex),
                        PlanEventEffect.DotTick,
                        identity,
                        (int)slot.StatusId,
                        PlannerClock.UnknownMs,
                        tickPotency * multiplier,
                        PlannerClock.UnknownMs,
                        slot.Stamp);
                }
            }
        }
    }

    // 把到期的自身状态与敌人身上状态清空。
    // 必须清空而不是把剩余算成 0：`PlanStatusSlot.IsActiveAt` 读的是绝对到期时刻，一个过期却仍带 StatusId 的格子会让 `owns-status` 继续为真（判据只看 id 与 Stamp）。
    private static void ExpireStatuses(ref PlannerState state, long atMs, ref PlanEventEmitter emitter)
    {
        for (var index = 0; index < state.SelfStatusCount; index++)
        {
            var slot = state.SelfStatuses[index];
            if (!slot.IsUsed || !slot.HasKnownExpiry || slot.ExpiresAtMs > atMs)
                continue;

            if (emitter.IsEnabled)
            {
                emitter.Emit(
                    PlanEventOrder.Key(slot.ExpiresAtMs, PlanEventKind.BuffExpired, index),
                    PlanEventEffect.StatusExpired,
                    PlanTargetId.None,
                    (int)slot.StatusId,
                    PlannerClock.UnknownMs,
                    0f,
                    slot.ExpiresAtMs,
                    slot.Stamp);
            }

            state.SelfStatuses[index].Expire();
        }

        for (var enemy = 0; enemy < state.EnemyCount; enemy++)
        {
            for (var slotIndex = 0; slotIndex < PlanCapacity.EnemyStatusesPerEnemy; slotIndex++)
            {
                var slot = state.Enemies[enemy].Statuses[slotIndex];
                if (!slot.IsUsed || !slot.HasKnownExpiry || slot.ExpiresAtMs > atMs)
                    continue;

                if (emitter.IsEnabled)
                {
                    emitter.Emit(
                        PlanEventOrder.Key(slot.ExpiresAtMs, PlanEventKind.BuffExpired, enemy * PlanCapacity.EnemyStatusesPerEnemy + slotIndex),
                        PlanEventEffect.StatusExpired,
                        state.Enemies[enemy].Identity,
                        (int)slot.StatusId,
                        PlannerClock.UnknownMs,
                        0f,
                        slot.ExpiresAtMs,
                        slot.Stamp);
                }

                state.Enemies[enemy].Statuses[slotIndex].Expire();
            }
        }
    }

    // 把两个计时器与歌的剩余按整段减掉；减到 0 的当场把层数清掉。
    private static void ApplyTimerDelta(ref PlannerState state, long songBefore, long deltaMs)
    {
        if (deltaMs <= 0)
            return;

        DecrementTimer(ref state, PlanGaugeField.MuseRemainingMs, PlanGaugeField.MuseStacks, deltaMs);
        DecrementTimer(ref state, PlanGaugeField.EthosRemainingMs, PlanGaugeField.EthosStacks, deltaMs);

        if (songBefore > deltaMs)
            state.SetGauge(PlanGaugeField.SongRemainingMs, (int)(songBefore - deltaMs), PlannerClock.UnknownMs, PlanFactStamp.Applied);
    }

    private static void DecrementTimer(ref PlannerState state, PlanGaugeField remainingField, PlanGaugeField stacksField, long deltaMs)
    {
        var remaining = GaugeOf(state, remainingField);
        if (remaining <= 0)
            return;

        var next = remaining - deltaMs;
        if (next <= 0)
        {
            state.SetGauge(remainingField, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
            state.SetGauge(stacksField, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        }
        else
        {
            state.SetGauge(remainingField, (int)next, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        }
    }

    /// <summary>这一段的诗心判定：挂歌自己的 3 秒计时器，不挂 DoT 的全局时钟。</summary>
    /// <para>两者被当成同一个（DoT 每跳顺手判一次）时，45 秒的歌会被判 15 次而不是 14 次，且「这一发 DoT 早挂晚挂」会改变诗心曲线。</para>
    private static void JudgeProcBoundaries(
        ref PlannerState state,
        long songBefore,
        long deltaMs,
        long sliceStartMs,
        ref PlanEventEmitter emitter)
    {
        if (songBefore <= 0 || SongOf(state) == 0)
            return;

        var interval = Facts.SongProcIntervalMs;
        if (interval <= 0)
            return;

        // 歌自己的进度由「剩余」反推，不另存一份：两处各记一次这首歌的进度，就一定会有一天两边不一样。
        var elapsedBefore = Facts.SongDurationMs - songBefore;
        var elapsedAfter = elapsedBefore + deltaMs;
        // 到期那一刻不判（边界严格早于歌时长）。
        var judgeUntil = Math.Min(elapsedAfter, Facts.SongDurationMs - 1);

        var firstBoundary = (elapsedBefore / interval) + 1;
        var lastBoundary = judgeUntil / interval;
        for (var boundary = firstBoundary; boundary <= lastBoundary; boundary++)
        {
            // 边界落在当前这一段里的绝对时刻：切片起点 + 相对切片起点的偏移。不能用 `state.NowMs`（那是切片末），
            // 否则同刻全序会把判定排到切片末尾，而它实际上发生在切片中间——于是「判定后恢复的那一层复唱」在区间边界上差一格。
            var atMs = sliceStartMs + ((boundary * interval) - elapsedBefore);
            JudgeRepertoire(ref state, atMs, boundary, ref emitter);
        }
    }

    /// <summary>歌的计时器走过一个 3 秒边界：问一句「这一次给不给诗心」（或贤者歌的减复唱）。</summary>
    /// <para>裁决不在这里做：判定通过 <see cref="PlanEventEmitter.Judge"/> 交给外面的策略——<see cref="PlanRandomPolicy.Explicit"/> 只认世界给的 <see cref="PlanRandomOutcome"/>，
    /// <see cref="PlanRandomPolicy.Quadrature"/> 按概率给一个确定性的期望结果。机制本身不许掷骰：它既拿不到 seed，也不该拿，拿到的只能是「这一次发生了没有」。</para>
    /// <para>判定键落在绝对时刻上：接缝 + <paramref name="atMs"/> + 歌内边界序号。绝对时刻跨歌唯一，于是「这首歌唱了多久才起」天然是另一条世界线，而「这一刀推进切多细」完全不影响键。</para>
    /// <para>Explicit 且没给裁决时停下（<see cref="PlanEventEmitter.Stopped"/>），调用方必须放弃这条世界线并把分布交回世界。计数照样推进（<c>GlobalProcTicks</c> 是「判了几次」），否则停下来的那一刻把已经发生的事也一起撤了。</para>
    private static void JudgeRepertoire(ref PlannerState state, long atMs, long boundary, ref PlanEventEmitter emitter)
    {
        var tick = GaugeOf(state, PlanGaugeField.GlobalProcTicks);
        state.SetGauge(PlanGaugeField.GlobalProcTicks, tick + 1, PlannerClock.UnknownMs, PlanFactStamp.Applied);

        var key = new PlanRandomKey(PlanRandomSource.SongRepertoire, atMs, (int)boundary);
        var request = PlanRandomRequest.Bernoulli(key, ProcPermille);
        if (!emitter.TryJudge(request, out var outcome))
        {
            // 这条世界线还没被裁决：停下，把分布交回世界。后果一个都还没施加。
            emitter.StopForRandom(request);
            return;
        }

        if (!outcome.Granted)
            return;

        if (SongOf(state) == SongMagesBallad)
        {
            GrantRepertoire(ref state, 1, atMs);

            if (emitter.IsEnabled)
            {
                emitter.Emit(
                    PlanEventOrder.Key(atMs, PlanEventKind.RandomResolution, (int)boundary),
                    PlanEventEffect.GaugeDelta,
                    PlanTargetId.None,
                    (int)PlanGaugeField.SoulVoice,
                    PlannerClock.UnknownMs,
                    SoulVoicePerRepertoire,
                    PlannerClock.UnknownMs,
                    PlanFactStamp.Applied);
            }

            return;
        }

        var before = GaugeOf(state, PlanGaugeField.Repertoire);
        GrantRepertoire(ref state, 1, atMs);
        var gained = GaugeOf(state, PlanGaugeField.Repertoire) - before;

        if (emitter.IsEnabled)
        {
            emitter.Emit(
                PlanEventOrder.Key(atMs, PlanEventKind.RandomResolution, (int)boundary),
                PlanEventEffect.GaugeDelta,
                PlanTargetId.None,
                (int)PlanGaugeField.Repertoire,
                PlannerClock.UnknownMs,
                gained,
                PlannerClock.UnknownMs,
                PlanFactStamp.Applied);
        }
    }

    /// <summary>把某个复唱组的下一层提前（贤者歌的诗心：碎心箭那一组减 7.5 秒）。</summary>
    public static void AdvanceRecastGroup(ref PlannerState state, int groupKey, long byMs, long nowMs)
    {
        var index = state.IndexOfRecastGroup(groupKey);
        if (index < 0)
            return;
        state.RecastGroups[index].AdvanceNextCharge(byMs, nowMs);
    }

    // 复唱恢复一层（可能跨过多个间隔，一次补够）。
    private static void RestoreCharges(ref PlanRecastSlot slot, long atMs, ref PlanEventEmitter emitter)
    {
        if (slot.Charges >= slot.MaxCharges || !PlannerClock.IsKnown(slot.NextChargeAtMs))
            return;
        if (slot.PerChargeMs <= 0)
            return;

        while (slot.Charges < slot.MaxCharges && slot.NextChargeAtMs <= atMs)
        {
            if (emitter.IsEnabled)
            {
                emitter.Emit(
                    PlanEventOrder.Key(slot.NextChargeAtMs, PlanEventKind.ChargeRestored, slot.GroupKey),
                    PlanEventEffect.ChargeRestored,
                    PlanTargetId.None,
                    slot.GroupKey,
                    PlannerClock.UnknownMs,
                    slot.Charges + 1,
                    slot.PerChargeMs,
                    PlanFactStamp.Applied);
            }

            slot.Charges++;
            slot.NextChargeAtMs += slot.PerChargeMs;
        }

        slot.Stamp = PlanFactStamp.Applied;
        if (slot.Charges >= slot.MaxCharges)
            slot.NextChargeAtMs = PlannerClock.UnknownMs;
    }

    // 写一个"立刻归零"的量：到期时刻设成刚过去，避免留一个"还活着"的假读法。
    private static void SetUnknownable(ref PlannerState state, PlanGaugeField field, int value, long expiresAtMs) =>
        state.SetGauge(field, value, expiresAtMs, PlanFactStamp.Applied);
}
