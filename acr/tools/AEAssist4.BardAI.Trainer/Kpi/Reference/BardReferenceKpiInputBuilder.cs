using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 参考侧的唯一合成帧的地方：把 <see cref="BardReferenceKpiFacts"/> 铺成与线上同形的
/// <see cref="BardKpiInput"/>（帧网格 100 ms、每帧 28 条动作行、同一份 <see cref="BardKpiSamples"/>）。
///
/// 三条硬口径：
///  * 帧网格 <c>0, 100, …, DurationMs</c>：末帧必须落在 <c>DurationMs</c>（即使它不整除 100），
///   否则积分的右端点会比战斗短一格。
///  * <see cref="BardKpiFrame.ForcedIdleMs"/> 是累计值：计算器用相邻帧差分，写单帧增量会让
///   <c>activeDt</c> 全错。
///  * 动作行逐帧重放：每个动作维护充能层数、一段充能结束时刻与施法游标；每帧先补 <c>AtMs</c> 前
///   已完成的充能，再消耗 <c>castAt &lt;= AtMs</c> 的施法。GCD 用逐帧的局部复唱、oGCD 用静态表；
///   这是近似（线上读的是实时充能），写进 <see cref="BardReferenceKpiMasks.ApproximateNotes"/>。
///
/// 拿不到的字段一律填中性值并用掩码声明算不了（<see cref="BardReferenceKpiMasks.Unmeasured"/>）：
/// 这里绝不把"不知道"写成 0 之后让计算器当真。
/// </summary>
internal static class BardReferenceKpiInputBuilder
{
    /// <summary>帧网格步长（毫秒），与线上采样分辨率同一档。</summary>
    public const long FrameStepMs = 100;

    /// <summary>把事实铺成输入。事实必须是可测的（<see cref="BardReferenceKpiFacts.IsMeasured"/>）。</summary>
    /// <param name="facts">读取器产出的事实。</param>
    public static BardKpiInput Build(BardReferenceKpiFacts facts) => Build(facts, maskMetrics: true, out _);

    /// <summary>
    /// 把事实铺成输入，并回报"重放里被丢掉的施法数"（正常应为 0：日志里出现的每一发都必须被消耗）。
    /// </summary>
    /// <param name="facts">读取器产出的事实。</param>
    /// <param name="droppedCasts">施法到达时 0 层、按"确实打了"回补的次数。</param>
    public static BardKpiInput Build(BardReferenceKpiFacts facts, out int droppedCasts) =>
        Build(facts, maskMetrics: true, out droppedCasts);

    /// <summary>
    /// 合帧。<paramref name="maskMetrics"/> = false 时不装配掩码——只服务控制台的诊断打印
    /// （`abc-uptime` 被掩码，但那一行仍要显示它算出来的值）。
    /// </summary>
    /// <param name="facts">读取器产出的事实。</param>
    /// <param name="maskMetrics">是否装配参考侧掩码。</param>
    /// <param name="droppedCasts">施法到达时 0 层、按"确实打了"回补的次数。</param>
    public static BardKpiInput Build(BardReferenceKpiFacts facts, bool maskMetrics, out int droppedCasts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!facts.IsMeasured)
            throw new ArgumentException("Reference facts are skipped; no KPI input can be built.", nameof(facts));

        droppedCasts = 0;
        var frameCount = FrameCount(facts.DurationMs);
        var frames = new BardKpiFrame[frameCount];
        var actions = new BardKpiActionSample[frameCount * BardActions.Count];
        var casts = CastTimesByAction(facts.Trace);
        var replay = StartReplay();

        var gcdTimes = facts.GcdCastAtMs;
        var gcdIndex = -1;
        var forcedCursor = 0;
        var forcedTotal = 0L;
        var ragingCursor = 0;
        var battleVoiceCursor = 0;
        var radiantCursor = 0;
        var hawksEyeCursor = 0;
        var causticCursor = 0;
        var stormCursor = 0;
        var causticActive = new List<BardReferenceKpiDotSpan>(4);
        var stormActive = new List<BardReferenceKpiDotSpan>(4);

        for (var frameIndex = 0; frameIndex < frameCount; frameIndex++)
        {
            var atMs = FrameAt(facts.DurationMs, frameIndex);

            // 被迫空转：累计到这一帧（整段已过的段 + 跨过这一帧那段的已过部分）。
            while (forcedCursor < facts.ForcedIdle.Count && facts.ForcedIdle[forcedCursor].EndMs <= atMs)
            {
                forcedTotal += facts.ForcedIdle[forcedCursor].LengthMs;
                forcedCursor++;
            }

            var forcedIdleMs = forcedTotal;
            if (forcedCursor < facts.ForcedIdle.Count && facts.ForcedIdle[forcedCursor].Contains(atMs))
                forcedIdleMs += atMs - facts.ForcedIdle[forcedCursor].StartMs;

            // 逐帧局部复唱：跨越这一帧的那一对相邻 GCD 的间隔；范围外 / 首尾空白回落到本场中位数。
            while (gcdIndex + 1 < gcdTimes.Count && gcdTimes[gcdIndex + 1] <= atMs)
                gcdIndex++;
            var gcdRecastMs = facts.GcdRecastMs;
            if (gcdIndex >= 0 && gcdIndex + 1 < gcdTimes.Count)
            {
                var interval = gcdTimes[gcdIndex + 1] - gcdTimes[gcdIndex];
                if (interval is >= BardReferenceKpiFactReader.MinGcdIntervalMs and <= BardReferenceKpiFactReader.MaxGcdIntervalMs)
                    gcdRecastMs = interval;
            }

            var raging = RemainingMs(facts.Raging, ref ragingCursor, atMs);
            var battleVoice = RemainingMs(facts.BattleVoice, ref battleVoiceCursor, atMs);
            var radiantFinale = RemainingMs(facts.RadiantFinale, ref radiantCursor, atMs);
            var hawksEye = RemainingMs(facts.HawksEye, ref hawksEyeCursor, atMs);
            var caustic = ActiveRemainingMs(facts.Caustic, ref causticCursor, causticActive, atMs, out var causticSnapshot);
            var storm = ActiveRemainingMs(facts.Storm, ref stormCursor, stormActive, atMs, out var stormSnapshot);

            // 中性值清单（拿不到的事实）：歌 / 量谱 / proc / 团辅窗 / 决策面一律填 0 或 false。
            // 它们的指标要么被掩码，要么本来就未测——中性值不会让计算器"算出一个看起来合理的数"。
            // 例外是目标数：FFLogs 事件不发布"附近有几个敌对目标"，但除被迫空转之外，
            // 一个在打输出的诗人手上必然有目标；填 1 与"空转只在 activeDt 上积"是同一口径，
            // 填 0 会让 `idle-free` 的宿主侧判据（无可打目标不算空转）把参考值也算成 0。
            frames[frameIndex] = new BardKpiFrame(
                atMs,
                BardSong.None,
                0,
                0,
                0,
                0,
                caustic,
                storm,
                causticSnapshot,
                stormSnapshot,
                raging,
                battleVoice,
                radiantFinale,
                0,
                hawksEye > 0,
                false,
                false,
                false,
                false,
                0,
                1,
                false,
                0,
                0,
                0,
                true,
                false,
                false,
                false,
                null,
                null,
                0f,
                0f,
                forcedIdleMs,
                0);

            for (var actionIndex = 0; actionIndex < BardActions.Count; actionIndex++)
            {
                var action = (BardAction)actionIndex;
                ref readonly var def = ref BardActions.Of(action);
                var recastMs = def.Kind == ActionKind.Gcd ? (float)gcdRecastMs : def.RecastMs;
                var maxCharges = def.MaxCharges;
                ref var state = ref replay[actionIndex];

                while (state.RechargeEndMs >= 0 && atMs >= state.RechargeEndMs)
                {
                    state.Charges++;
                    state.RechargeEndMs = state.Charges < maxCharges ? state.RechargeEndMs + (long)recastMs : -1L;
                }

                var times = casts[actionIndex];
                while (state.Cursor < times.Count && times[state.Cursor] <= atMs)
                {
                    var castAtMs = times[state.Cursor];
                    state.Cursor++;
                    // 施法永远要消耗：时间戳抖动几十毫秒就会让"回层"晚于这一发，
                    // 把它丢掉会让这段一直停在满层、凭空记出整段空转。0 层时按"这一发确实打了"处理：
                    // 认那一层已经回好、被这一发吃掉（层数保持 0，复唱从这一发起算），并计数——
                    // 正常应为 0，非 0 就不许静默。
                    if (state.Charges <= 0)
                    {
                        droppedCasts++;
                        state.Charges = 0;
                        state.RechargeEndMs = castAtMs + (long)recastMs;
                        continue;
                    }

                    state.Charges--;
                    if (state.RechargeEndMs < 0)
                        state.RechargeEndMs = castAtMs + (long)recastMs;
                }

                var cooldown = state.RechargeEndMs >= 0 ? Math.Max(0L, state.RechargeEndMs - atMs) : 0L;
                var ready = state.Charges > 0 && cooldown <= 0;
                actions[(frameIndex * BardActions.Count) + actionIndex] = new BardKpiActionSample(
                    ready,
                    cooldown,
                    (byte)Math.Clamp(state.Charges, 0, byte.MaxValue),
                    maxCharges,
                    recastMs);
            }
        }

        var totalForcedMs = facts.ForcedIdleMs;
        return new BardKpiInput
        {
            Scenario = string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"reference:{facts.ReportCode}:f{facts.FightId}"),
            Schedule = string.IsNullOrEmpty(facts.FightName) ? "replay" : facts.FightName,
            DurationMs = facts.DurationMs,
            ActiveMs = Math.Max(0L, facts.DurationMs - totalForcedMs),
            ForcedIdleMs = totalForcedMs,
            InvulnerableMs = 0,
            GcdSubmissions = facts.GcdCastCount,
            DotUptime = facts.DotUptime,
            WastedBurstMs = 0,
            ControlViolations = 0,
            Trace = facts.Trace,
            Samples = new BardKpiSamples(frames, actions, truncated: false, gapCount: 0, maxGapMs: FrameStepMs),
            BlockedActions = 0,
            DotUptimeSource = "reference DoT tick spans over boss-targetable time",
            Unmeasured = maskMetrics
                ? BardReferenceKpiMasks.Unmeasured()
                : new SortedDictionary<string, string>(StringComparer.Ordinal),
            ApproximateNotes = BardReferenceKpiMasks.ApproximateNotes,
            UntestedNotes = [BardReferenceKpiMasks.MuseNote],
        };
    }

    /// <summary>帧数：<c>0, 100, …, DurationMs</c> 的个数（末帧必落在 <c>DurationMs</c>）。</summary>
    public static int FrameCount(long durationMs)
    {
        if (durationMs <= 0)
            return 1;
        var steps = durationMs / FrameStepMs;
        return durationMs % FrameStepMs == 0 ? (int)steps + 1 : (int)steps + 2;
    }

    /// <summary>第 <paramref name="frameIndex"/> 帧的时刻（末帧 = <c>DurationMs</c>）。</summary>
    public static long FrameAt(long durationMs, int frameIndex)
    {
        var atMs = frameIndex * FrameStepMs;
        return atMs < durationMs ? atMs : Math.Max(0L, durationMs);
    }

    // 按 BardAction 下标铺的施法时刻表：轨迹按时刻升序，所以每张表也是升序的（重放游标只前进）。
    private static List<long>[] CastTimesByAction(IReadOnlyList<EpisodeTrace> trace)
    {
        var casts = new List<long>[BardActions.Count];
        for (var index = 0; index < casts.Length; index++)
            casts[index] = [];
        for (var index = 0; index < trace.Count; index++)
        {
            var entry = trace[index];
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action))
                continue;
            casts[(int)action].Add(entry.AtMs);
        }

        return casts;
    }

    // 每个动作的重放状态：充能层数（初值 = 表声明上限）与一段充能结束时刻（-1 = 没有在充能）。
    private struct ReplayState
    {
        public int Charges;
        public long RechargeEndMs;
        public int Cursor;
    }

    private static ReplayState[] StartReplay()
    {
        var replay = new ReplayState[BardActions.Count];
        for (var index = 0; index < replay.Length; index++)
        {
            replay[index] = new ReplayState
            {
                Charges = BardActions.Of((BardAction)index).MaxCharges,
                RechargeEndMs = -1L,
                Cursor = 0,
            };
        }

        return replay;
    }

    // 覆盖段剩余：游标跨帧单调前进，命中段内返回"终点 − 当前时刻"，否则 0。
    private static long RemainingMs(IReadOnlyList<BardReferenceKpiSpan> spans, ref int cursor, long atMs)
    {
        while (cursor < spans.Count && spans[cursor].EndMs <= atMs)
            cursor++;
        if (cursor < spans.Count && spans[cursor].Contains(atMs))
            return spans[cursor].EndMs - atMs;
        return 0L;
    }

    // DoT 的剩余与快照倍率：段是逐次施加（多目标可能重叠），取覆盖到最晚的那一条——
    // 世界的帧行只带"当前目标"的剩余，参考侧没有当前目标，用"任一 boss 身上最晚的终点"代替。
    // 刷新点因此会看到剩余抬升，计算器那套"抬升 = 刷新"的判据才成立（裁剪不会恒 0）。
    // 倍率取那一段自己的（跳伤 `multiplier`），不在任何段内时是 1.0。
    private static long ActiveRemainingMs(
        IReadOnlyList<BardReferenceKpiDotSpan> spans,
        ref int cursor,
        List<BardReferenceKpiDotSpan> active,
        long atMs,
        out float snapshotMultiplier)
    {
        while (cursor < spans.Count && spans[cursor].Span.StartMs <= atMs)
        {
            active.Add(spans[cursor]);
            cursor++;
        }

        var remaining = 0L;
        snapshotMultiplier = 1f;
        var write = 0;
        for (var index = 0; index < active.Count; index++)
        {
            var dot = active[index];
            if (dot.Span.EndMs <= atMs)
                continue;
            active[write++] = dot;
            var left = dot.Span.EndMs - atMs;
            if (left <= remaining)
                continue;
            remaining = left;
            snapshotMultiplier = dot.SnapshotMultiplier;
        }

        if (write < active.Count)
            active.RemoveRange(write, active.Count - write);
        return remaining;
    }
}

