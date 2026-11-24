namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 窗口库存账：一段战斗里每个爆发窗起点上，各项资源的「到手量 vs 窗间观测到的增量」。
/// <para>
/// 时间跨度是「窗到窗」而不是「拍到拍」：既有工具（gene miner / 优先级后悔值 / 策略搜索）问的是「这一拍有没有更好的选择」，
/// 那套问法对碎心箭的局部后悔恰好为 0（窗外打它 180 威力零成本，扣住当拍也是 0），损失要到 20–100 秒后窗开才兑现。
/// 这个账问的是：窗开那一刻各资源实际到手多少、窗间长出来过多少、差的那部分是攒不出来还是被花在窗外了。
/// </para>
/// <para>
/// <see cref="InventoryResourceRow.CapacityLowerBound"/> 取两个下界里大的那个（上一窗结束时的库存加窗间逐帧观测到的增量，
/// 以及窗头手上加上窗间被花掉的——消耗证据也是产出证据），且不钳到 cap；这里一律不建复唱模型（复唱速率随歌与诗心判定变，
/// 静态事实推出来的上界会低于真实产出，把账算成自相矛盾，见 <see cref="InventoryResourceTable"/>）。
/// </para>
/// <para>
/// 覆盖范围：每格的「窗间 + 窗内」两笔消耗合起来覆盖 <c>[0, 最后一窗结束)</c>，彼此不重叠也不漏；之后的施放不进任何一格
/// （数量由 <see cref="CastsAfterLastWindow"/> 单独报出）。窗间是 <c>[上一窗结束, 本窗开)</c>、窗内是 <c>[本窗开, 本窗止)</c>，
/// 与增量那边 <c>(上一窗结束, 本窗开]</c> 不同侧，因为采样先于同一毫秒的施放。
/// </para>
/// <para>
/// 「采样先于同一毫秒的施放」是输入契约：两条跑道都必须交出消费**之前**的读数（episode 由 <see cref="EpisodeInventoryProbe"/>
/// 在 <c>BeforeSettlement</c> 取，replay 经 <c>RoutineHost.InventoryRecorder</c> 在决策之前取），所以
/// <see cref="ReadingAt"/> 读到的是判据要的 <c>c</c>，而不是恒小 1 的消费后值。新增跑道必须补齐这一条。
/// </para>
/// <para>读不出来时整体退化成 <see cref="Unreadable"/>（空表 + <c>IsReadable = false</c>），绝不补 0 冒充「没有缺口」。</para>
/// </summary>
internal sealed record WindowInventoryLedger(
    IReadOnlyList<InventoryWindow> Windows,
    IReadOnlyList<(long AtMs, uint GameId)> Casts,
    long DurationMs,
    bool IsReadable)
{
    /// <summary>读不出来时的哨兵：空窗表、不可读。不补 0。</summary>
    public static WindowInventoryLedger Unreadable { get; } = new([], [], 0, false);

    /// <summary>这一场的爆发窗个数。</summary>
    public int WindowCount => Windows.Count;

    /// <summary>
    /// 逐帧库存采样（时刻升序）。账的算术只用它数增量；缺口队列判「那一发消费时的层数」也从这里取。
    /// 输入契约：每条记录是那一毫秒动作结算**之前**的读数，两条跑道都按这一侧交样本。
    /// </summary>
    public IReadOnlyList<InventorySample> Samples { get; init; } = [];

    /// <summary>
    /// 取某一槽位在 <paramref name="atMs"/> 那一刻的「层数 + 当时的上限」：取不晚于该时刻的最后一帧（早于第一帧时退回第一帧），
    /// 所以读到的是消费**前**的层数。没有采样、或该槽位在这一拍没被观测时返回 null——绝不补 0 冒充「层数是 0」。
    /// </summary>
    public (long Value, int Cap)? ReadingAt(InventorySlot slot, int declaredCap, long atMs)
    {
        if (Samples.Count == 0)
            return null;

        var sample = SampleAt(Samples, atMs);
        if (sample is null || !sample.Value.IsKnown(slot))
            return null;

        return (sample.Value.ValueOf(slot), sample.Value.CapOf(slot, declaredCap));
    }

    /// <summary>最后一窗结束之后的施放数：落在账的覆盖范围之外，不进任何一格，单独报出来。</summary>
    public long CastsAfterLastWindow
    {
        get
        {
            if (Windows.Count == 0)
                return Casts.Count;

            var lastEndMs = Windows[^1].EndMs;
            long count = 0;
            for (var index = 0; index < Casts.Count; index++)
            {
                if (Casts[index].AtMs >= lastEndMs)
                    count++;
            }

            return count;
        }
    }

    /// <summary>
    /// 从「逐帧库存快照 + 成功施放序列」算出一整份账；窗由施放序列自己推（<see cref="WindowInventoryWindows"/>），
    /// 所以没有战斗轴也能算。
    /// </summary>
    /// <param name="samples">逐帧库存快照（时刻升序）。</param>
    /// <param name="casts">这一场成功施放的序列（时刻升序；只用来数消耗与开窗）。</param>
    /// <param name="durationMs">这一场的时长（毫秒；只进报告）。</param>
    public static WindowInventoryLedger From(
        IReadOnlyList<InventorySample> samples,
        IReadOnlyList<(long AtMs, uint GameId)> casts,
        long durationMs = 0)
    {
        var spans = WindowInventoryWindows.Derive(casts);
        if (spans.Count == 0)
            return new WindowInventoryLedger([], casts, durationMs, samples.Count > 0) { Samples = samples };

        List<InventoryWindow> windows = new(spans.Count);
        for (var index = 0; index < spans.Count; index++)
        {
            var span = spans[index];
            // 第一个窗用战斗开始时刻当"上一窗结束"：那一刻的库存就是第一帧那份。
            var previousEndMs = index == 0 ? 0 : spans[index - 1].EndMs;
            var carried = SampleAt(samples, previousEndMs);
            var arrived = SampleAt(samples, span.StartMs);
            if (carried is null || arrived is null)
            {
                windows.Add(new InventoryWindow(index, span.StartMs, span.EndMs, []));
                continue;
            }

            var carriedSample = carried.Value;
            var arrivedSample = arrived.Value;
            List<InventoryResourceRow> rows = new(InventoryResourceTable.All.Count);
            for (var resourceIndex = 0; resourceIndex < InventoryResourceTable.All.Count; resourceIndex++)
            {
                rows.Add(RowOf(
                    InventoryResourceTable.All[resourceIndex],
                    in carriedSample,
                    in arrivedSample,
                    previousEndMs,
                    span,
                    samples,
                    casts));
            }

            windows.Add(new InventoryWindow(index, span.StartMs, span.EndMs, rows));
        }

        return new WindowInventoryLedger(windows, casts, durationMs, samples.Count > 0) { Samples = samples };
    }

    // 一格：上一窗结束的库存 → 窗间观测到的增量 → 窗头的真实到手量。
    private static InventoryResourceRow RowOf(
        InventoryResource resource,
        in InventorySample carried,
        in InventorySample arrived,
        long previousEndMs,
        in InventoryWindowSpan span,
        IReadOnlyList<InventorySample> samples,
        IReadOnlyList<(long AtMs, uint GameId)> casts)
    {
        // 消耗归因两边都按半开区间数，保证每一发只落在一格里。与增量那边 `(上一窗结束, 本窗开]` 不同侧是故意的：
        // 库存在一拍上先采样、后施放，所以落在「上一窗结束」的施放属于窗间、落在「本窗开」的属于窗内。
        // 改成同一侧会让恒等式 arrived = carried + increments − spentOutside − overflow 在边界上差一发。
        var spentOutside = CountCasts(casts, resource.ConsumerGameIds, previousEndMs, span.StartMs);
        var usedInside = CountCasts(casts, resource.ConsumerGameIds, span.StartMs, span.EndMs);
        var cap = arrived.CapOf(resource.Slot, resource.Cap);
        var arrivedValue = arrived.ValueOf(resource.Slot);
        var carriedOver = carried.ValueOf(resource.Slot);

        // 上限为 0（贤者歌里的诗心）：这一行在这个窗里不适用，不硬算缺口。
        if (cap <= 0)
        {
            return new InventoryResourceRow(
                resource.Key,
                resource.Unit,
                0,
                0,
                arrivedValue,
                0,
                0,
                0,
                spentOutside,
                usedInside,
                InventoryRowKind.NotApplicable,
                arrivedValue > 0,
                arrived.AtMs,
                null);
        }

        // 诗心：层数可观测，但产出受在场那首歌与 0.8 概率约束，缺口不可能归因给选择；消耗单位是发（一发 4 层），
        // 拿发数比层数没有意义。这一档只报窗头层数与发数，不报 headroom / capacityLowerBound。
        var observedOnly = resource.Accounting == InventoryAccounting.ObservedOnly;

        // 到手量超过上限是硬矛盾（采样或记账出错），护栏把它标出来，缺口不报负数。
        var headroom = observedOnly ? (long?)null : Math.Max(0, cap - arrivedValue);
        var overflow = arrivedValue > cap;

        // 没有被动恢复（DoT 剩余毫秒、尾声）：时间不产生库存，「攒了几份」不成立，只报窗头余量。
        if (resource.Accounting == InventoryAccounting.Remainder)
        {
            return new InventoryResourceRow(
                resource.Key,
                resource.Unit,
                cap,
                carriedOver,
                arrivedValue,
                headroom,
                0,
                null,
                spentOutside,
                usedInside,
                InventoryRowKind.TimeUnbounded,
                overflow,
                arrived.AtMs,
                resource.Note);
        }

        // 窗间观测到的增量：逐帧采样里正向差值之和，不是按复唱推出来的份数（军神歌会推进碎心箭复唱组，速率随歌与 proc 变）。
        // 它只是观测下界：动作队列在充能转好那一刻放行的那一发，会让那一层在前后两帧里都读不到。
        var increments = CountIncrements(samples, resource.Slot, previousEndMs, span.StartMs);

        // 窗间库存的模型无关下界：记 a=窗头到手、c=窗间起点携带、g=期间真的长出来过多少、s=窗间花掉、o≥0=满层溢出，
        // 恒等式 a = c + g − s − o 给出 c + g = a + s + o ≥ a + s，于是下界既可以是 `c + increments`，
        // 也可以是「窗头手上的 + 窗间花掉的」（每一发消耗自身也在证明产出），取大的那个。
        // 不钳 cap：池只装 3 层，窗间照样可能长出来 15 层；钳了就会比同一行的消耗证据还小，账自己打自己。
        // 要不要判「窗头攒不满」是拿这一列与 cap 比，二者等价（min(cap, M) < cap ⟺ M < cap），kind 逐位不变。
        var capacityLowerBound = Math.Max(carriedOver + increments, arrivedValue + spentOutside);

        // 护栏只报不可能状态（到手量超过上限）：不拿「花掉的」与「观测到的产出」比，采样粒度当矛盾会天天报警。
        var inconsistent = overflow;

        // 分档：满格不算缺口；下界够得着上限 = 本可以攒满，可咎责；够不着 = 就算一发不花也攒不满，是产出约束。
        var kind = observedOnly
            ? InventoryRowKind.ObservedOnly
            : headroom is 0
                ? InventoryRowKind.Full
                : capacityLowerBound < cap
                    ? InventoryRowKind.RegenCapped
                    : InventoryRowKind.Headroom;

        return new InventoryResourceRow(
            resource.Key,
            resource.Unit,
            cap,
            carriedOver,
            arrivedValue,
            headroom,
            increments,
            observedOnly ? null : capacityLowerBound,
            spentOutside,
            usedInside,
            kind,
            inconsistent,
            arrived.AtMs,
            resource.Note);
    }

    // 数 [fromMs, toMs) 里"属于这些动作"的施放次数。
    // 日志跑道也调它：窗间/窗内两个区间的口径只许有一份，各写一份就会在边界上对不上账。
    internal static long CountCasts(
        IReadOnlyList<(long AtMs, uint GameId)> casts,
        IReadOnlyList<uint> consumerGameIds,
        long fromMs,
        long toMs)
    {
        if (toMs <= fromMs)
            return 0;

        long count = 0;
        for (var index = 0; index < casts.Count; index++)
        {
            var (atMs, gameId) = casts[index];
            if (atMs < fromMs)
                continue;
            if (atMs >= toMs)
                break;
            if (consumerGameIds.Contains(gameId))
                count++;
        }

        return count;
    }

    // 窗间观测到的正向增量之和：逐帧对比这一行的值，只累加上涨的那部分。
    // 下降是消耗（另有 spentOutside/usedInside 数），不是"负增量"，所以不抵消。
    private static long CountIncrements(
        IReadOnlyList<InventorySample> samples,
        InventorySlot slot,
        long fromMs,
        long toMs)
    {
        if (samples.Count == 0 || toMs <= fromMs)
            return 0;

        var index = FirstIndexAfter(samples, fromMs);
        var previous = index > 0 ? samples[index - 1].ValueOf(slot) : samples[0].ValueOf(slot);
        long increments = 0;
        for (; index < samples.Count && samples[index].AtMs <= toMs; index++)
        {
            var value = samples[index].ValueOf(slot);
            if (value > previous)
                increments += value - previous;
            previous = value;
        }

        return increments;
    }

    // 第一个晚于 atMs 的帧下标（全都不晚于时返回 Count）。
    private static int FirstIndexAfter(IReadOnlyList<InventorySample> samples, long atMs)
    {
        var low = 0;
        var high = samples.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (samples[middle].AtMs <= atMs)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }

    // 取"不晚于 atMs 的最后一帧"；早于第一帧时退回第一帧（开打那一刻的库存就是第一帧那份）。
    private static InventorySample? SampleAt(IReadOnlyList<InventorySample> samples, long atMs)
    {
        if (samples.Count == 0)
            return null;

        var low = 0;
        var high = samples.Count - 1;
        var found = -1;
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            if (samples[middle].AtMs <= atMs)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found >= 0 ? samples[found] : samples[0];
    }
}
