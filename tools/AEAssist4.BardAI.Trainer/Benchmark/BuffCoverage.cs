using System.Globalization;
using System.Text;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 增伤覆盖率读数（`docs/plans/2026-10-23-buff-coverage-and-distillation.md` §3/§4）：
/// **一侧的 GCD / oGCD 里有多大比例落在该侧自己的增伤窗内**。它不是威力比，也不进任何决策——
/// 只在报告阶段算一次，读的是已经跑完的两侧施放表。
///
/// 口径（两侧相同）：
///   * 增伤窗只有三种：猛者强击（RS）、战斗之声（BV）、光明神的最终乐章（RF）。窗口长度**从
///     `SimulatedActionSpecs.BardDefaults` 的状态表取**（RS→125、BV→141、RF→2964），这里不另写一份
///     时长常量；
///   * 窗口起点 = 该侧自己那发 buff 的施放时刻；RS 窗口同时是"这个爆发段"的锚点，BV / RF 的窗口
///     只有与这一段 RS 窗口有**时间重叠**时才归进这一段（这份数据里 BV/RF 常在 RS 前一两秒按下，
///     按"RS 之后"归属会把它们错挂到上一段；散在段外的 BV/RF 不算）；
///   * 只有**已对齐窗**参与分子：解析侧的窗起点与最近一个我们侧 RS 起点的偏移必须小于
///     <see cref="IntentMatch.OffsetToleranceMs"/>（与 `IntentMatch` 的主读数同一条排除）。没有对齐的
///     窗整窗不计，但会在 `windows.excludedParse` / `windows.excludedOurs` 里数出来，绝不静默丢；
///   * 分母是**该侧在视界内的全部** GCD / oGCD 施放——不是在窗内的那些。否则 RS 覆盖率按定义恒为
///     100%，读数就没有意义。落在窗外的施放只进分母、不进分子；
///   * RS / BV / RF 的施放本身既不是分子也不是分母（它们是窗口的定义，不是吃窗口的伤害发）；
///   * 加权版的权重是 `BardActions.Of(action).BasePotency` 的代理值（不是真实伤害权重），只作报告；
///     不在 `BardActions` 里的动作（解析侧职能动作、道具等）权重按 0 计，等价于不进加权分母。
///
/// 除了上面这套**对齐口径**（`aligned-windows`，窗集合依赖我们自己的窗起点，两臂分母不同），
/// 还有一套**固定口径**（<see cref="FixedScope"/> = `parse-windows`）：窗集合只由解析侧定义
/// （每一发解析侧猛者强击起 20 秒，BV/RF 仍按重叠归属并进这一窗集合），两侧共用同一份窗区间，
/// 因此读数可以跨臂比较。两套口径同时报，谁也不替代谁。
///
/// 另有两个只读读数：<see cref="SongOnBurst"/>（一侧的爆发窗被放浪神覆盖的面积比例）与
/// <see cref="SongCycleStarts"/>（一侧相邻两次放浪神起点的毫秒差）。它们同样不进任何决策。
///
/// 所有值对象都嵌在这个静态类里：这一份读数只有一组紧密相关的值，放进一个顶层类型里读起来更清楚。
/// </summary>
public static class BuffCoverage
{
    /// <summary>一次施放：相对战斗开始的毫秒、规范动作 id、是否 GCD。</summary>
    public readonly record struct Cast(long AtMs, uint ActionId, bool IsGcd);

    /// <summary>一扇增伤窗：种类（`BardActions.Of(...).Key`）、起点、终点（半开区间）。</summary>
    public readonly record struct BuffWindow(string Kind, long StartMs, long EndMs);

    /// <summary>一侧在**一个**已对齐窗里的逐窗读账：窗口清单 + 窗内计数。</summary>
    public sealed record Segment(
        long RsStartMs,
        long RsEndMs,
        IReadOnlyList<BuffWindow> Windows,
        int RsGcds,
        int RsOgcds,
        int AnyBuffGcds,
        int AnyBuffOgcds,
        double RsGcdPotency,
        double AnyBuffGcdPotency);

    /// <summary>一侧的合计：分母计数 + 分子计数 + 五个占比。</summary>
    public sealed record Totals(
        int Gcds,
        int Ogcds,
        int RsGcds,
        int RsOgcds,
        int AnyBuffGcds,
        int AnyBuffOgcds,
        double GcdPotency,
        double RsGcdPotency,
        double AnyBuffGcdPotency)
    {
        /// <summary>没有可统计的施放时的空合计。</summary>
        public static Totals Zero { get; } = new(0, 0, 0, 0, 0, 0, 0d, 0d, 0d);

        /// <summary>GCD 里落在任一已对齐 RS 窗内的比例；分母 0 时返回 0。</summary>
        public double RsGcdShare => Gcds == 0 ? 0d : (double)RsGcds / Gcds;

        /// <summary>oGCD 里落在任一已对齐 RS 窗内的比例；分母 0 时返回 0。</summary>
        public double RsOgcdShare => Ogcds == 0 ? 0d : (double)RsOgcds / Ogcds;

        /// <summary>GCD 里落在 RS ∪ BV ∪ RF 并集内的比例；分母 0 时返回 0。</summary>
        public double AnyBuffGcdShare => Gcds == 0 ? 0d : (double)AnyBuffGcds / Gcds;

        /// <summary>oGCD 里落在 RS ∪ BV ∪ RF 并集内的比例；分母 0 时返回 0。</summary>
        public double AnyBuffOgcdShare => Ogcds == 0 ? 0d : (double)AnyBuffOgcds / Ogcds;

        /// <summary>按基础威力代理加权的 RS GCD 覆盖率；权重和 0 时返回 0。</summary>
        public double RsGcdShareByPotency => GcdPotency <= 0d ? 0d : RsGcdPotency / GcdPotency;

        /// <summary>按基础威力代理加权的 RS ∪ BV ∪ RF GCD 覆盖率；权重和 0 时返回 0。</summary>
        public double AnyBuffGcdShareByPotency => GcdPotency <= 0d ? 0d : AnyBuffGcdPotency / GcdPotency;

        /// <summary>两个合计相加（跨 parse / 跨运行聚合）。</summary>
        public static Totals operator +(Totals left, Totals right) => new(
            left.Gcds + right.Gcds,
            left.Ogcds + right.Ogcds,
            left.RsGcds + right.RsGcds,
            left.RsOgcds + right.RsOgcds,
            left.AnyBuffGcds + right.AnyBuffGcds,
            left.AnyBuffOgcds + right.AnyBuffOgcds,
            left.GcdPotency + right.GcdPotency,
            left.RsGcdPotency + right.RsGcdPotency,
            left.AnyBuffGcdPotency + right.AnyBuffGcdPotency);
    }

    /// <summary>一侧的放浪神覆盖读数：爆发窗总长、被放浪神覆盖的毫秒数、两者之比。</summary>
    public readonly record struct SongBurst(long WindowMs, long CoveredMs)
    {
        /// <summary>没有爆发窗时的空读数。</summary>
        public static SongBurst Zero { get; } = new(0, 0);

        /// <summary>被覆盖的比例；爆发窗总长 0 时返回 0（不返回 NaN），并夹在 [0,1]。</summary>
        public double Share => WindowMs <= 0
            ? 0d
            : Math.Min(1d, (double)CoveredMs / WindowMs);

        /// <summary>两个读数相加（跨 parse / 跨运行聚合）。</summary>
        public static SongBurst operator +(SongBurst left, SongBurst right) => new(
            left.WindowMs + right.WindowMs,
            left.CoveredMs + right.CoveredMs);
    }

    /// <summary>一对已对齐窗：解析侧起点、我们侧起点、偏移与两侧逐窗读账。</summary>
    public sealed record Window(
        int Run,
        int Index,
        long ParseStartMs,
        long OurStartMs,
        long OffsetMs,
        Segment Parse,
        Segment Ours);

    /// <summary>一条 parse 与它那次运行的逐窗读账 + 两侧合计。</summary>
    public sealed record Pair(
        IReadOnlyList<Window> Windows,
        int ExcludedParseWindows,
        int OurRsWindows,
        Totals Parse,
        Totals Ours);

    /// <summary>报告聚合的一行输入：榜名次 + 运行编号 + 视界 + 两侧施放表。</summary>
    public sealed record RowInput(
        int Rank,
        int RunId,
        long HorizonMs,
        IReadOnlyList<Cast> Parse,
        IReadOnlyList<Cast> Ours);

    /// <summary>一条 parse 自己的两侧小计（我们侧按配到的那次运行算；同长的行会重复同一份运行）。</summary>
    public sealed record RowTotals(int Rank, int RunId, Totals Parse, Totals Ours);

    /// <summary>
    /// 报告层读账：两侧合计 + 逐 parse 小计 + 逐窗明细 + 口径标签 + 固定窗口口径 + 两个放浪神读数。
    /// `Parse` / `Ours` 是**对齐口径**（`aligned-windows`）；`FixedParse` / `FixedOurs` 是
    /// **固定口径**（<see cref="FixedScope"/>），`FixedWindows` 是后者用到的解析侧猛者强击窗数。
    /// </summary>
    public sealed record Report(
        string Scope,
        string Rule,
        string Weight,
        int Parses,
        int Runs,
        int AlignedWindows,
        int ExcludedParseWindows,
        int ExcludedOurWindows,
        Totals Parse,
        Totals Ours,
        IReadOnlyList<Window> Windows,
        IReadOnlyList<RowTotals> PerParse,
        Totals FixedParse,
        Totals FixedOurs,
        int FixedWindows,
        SongBurst SongOnBurstParse,
        SongBurst SongOnBurstOurs,
        IReadOnlyList<long> SongCycleParse,
        IReadOnlyList<long> SongCycleOurs);

    /// <summary>口径标签：分子只取已对齐窗。</summary>
    public const string AlignedWindowScope = "aligned-windows";

    /// <summary>口径标签：窗集合只用解析侧每一发猛者强击起的 20 秒，不按两侧起点偏移筛。</summary>
    public const string FixedScope = "parse-windows";

    /// <summary>加权版口径标签（报告里原样写出）。</summary>
    public const string PotencyWeight = "basePotency proxy";

    // 三种增伤 buff 与它们各自的权威状态 id。动作 id 从 `BardActions` 取，窗口时长从模拟器的状态表取
    // （`SimulatedActionSpecs.BardDefaults` 的 `AppliedStatuses`）——这里只有"哪条状态"的映射，
    // 没有第二份时长。表里缺一条就当场抛，不静默退化成某个默认秒数。
    private static readonly (BardAction Action, uint StatusId)[] BuffActions =
    [
        (BardAction.RagingStrikes, BardStatusIds.RagingStrikes),
        (BardAction.BattleVoice, BardStatusIds.BattleVoice),
        (BardAction.RadiantFinale, BardStatusIds.RadiantFinale),
    ];

    private static readonly Dictionary<BardAction, long> BuffDurations = BuildDurations();

    private static readonly HashSet<uint> BuffActionIds = BuildBuffActionIds();

    // 窗起点的动作 id：猛者强击（`raging-strikes`，guid 101）。与 `IntentMatch.BurstWindowStartCanonicalId`
    // 是同一个动作，但这里从动作表推，不另抄一个数。
    private static readonly uint RsActionId = BardActions.Of(BardAction.RagingStrikes).CanonicalId;

    // 两种窗的键（`BardActions.Of(...).Key`）：对齐口径里它们由 `BuildSegment` 产出，固定口径里只用来
    // 在同一个窗集合里区分 RS 窗与 BV/RF 窗。
    private static readonly string RsWindowKind = BardActions.Of(BardAction.RagingStrikes).Key.Value;

    // 放浪神（`wanderers-minuet`，guid 3559）的动作 id。动作表里就有，不另抄 3559。
    private static readonly uint MinuetActionId = BardActions.Of(BardAction.WanderersMinuet).CanonicalId;

    // 放浪神窗口的长度：包内唯一的歌时长常量在 `BardSongCoverage.SongDurationMs`（45 000 ms，与模拟器
    // `SetSong(..., 45_000)` 同源）。`BardSongs` 在 Demo 包里，训练器不引用它；这里用 BardAI 包里
    // 同一个数，不另写一份。
    private const long SongWindowMs = BardSongCoverage.SongDurationMs;

    // 固定口径的窗长：解析侧每一发猛者强击起的 20 秒。与主读数 `IntentMatch.BurstWindowMs` 是同一个常量
    // （状态表里 RS 的时长也是 20 000，两处一致）。
    private const long RagingStrikesWindowMs = IntentMatch.BurstWindowMs;

    private static readonly string Rule = string.Format(
        CultureInfo.InvariantCulture,
        "shares are over ALL GCD/oGCD casts of that side inside [0, durationMs); only RS windows whose start is "
        + "within {0} ms of the other side's RS start are counted, and BV/RF windows count only when their window "
        + "overlaps the segment's RS window; RS/BV/RF casts are excluded from both numerator and denominator",
        IntentMatch.OffsetToleranceMs);

    // 固定口径的规则文字：窗集合只来自解析侧，两侧共用，所以同一份窗集合下两侧的分母同定义、可跨臂比较。
    private static readonly string FixedRule = string.Format(
        CultureInfo.InvariantCulture,
        "window set = every parse-side raging-strikes cast starts one {0} ms window (no offset filter); the parse "
        + "side's own BV/RF windows are merged into that set when they overlap its RS window and the same set is "
        + "applied to both sides; shares are over ALL GCD/oGCD casts of that side inside [0, durationMs); "
        + "RS/BV/RF casts are excluded from both numerator and denominator",
        RagingStrikesWindowMs);

    /// <summary>
    /// 策略侧：从一次执行的逐发轨迹取施放表。视界外的发不参与；**只保留 `BardActions` 里的动作**：
    /// trace 的 `IsGcd = false` 同时覆盖 oGCD 与道具，药水 id 不在 `BardActions` 里，若把它当 oGCD
    /// 会污染分母（解析侧的道具行是按 `kind` 单独排除的）。
    /// </summary>
    public static IReadOnlyList<Cast> FromTrace(IReadOnlyList<EpisodeTrace> trace, long horizonMs)
    {
        ArgumentNullException.ThrowIfNull(trace);
        var casts = new List<Cast>(trace.Count);
        if (horizonMs <= 0)
            return casts;
        foreach (var entry in trace)
        {
            if (entry.AtMs < 0 || entry.AtMs >= horizonMs)
                continue;
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out _))
                continue;
            casts.Add(new Cast(entry.AtMs, entry.ActionId, entry.IsGcd));
        }

        return casts;
    }

    /// <summary>
    /// 解析侧：从记录里的施法行取施放表。`kind` 只认 `gcd` / `ogcd`；`item`（爆发药）与 `unknown`
    /// （职能动作、冲刺等）不是 GCD/oGCD 施放，直接不进这张表。
    /// </summary>
    public static IReadOnlyList<Cast> FromRecordedCasts(FflogsReferenceSequence parse, long horizonMs)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var casts = new List<Cast>(parse.Actions.Count);
        if (horizonMs <= 0)
            return casts;
        foreach (var row in parse.Actions)
        {
            if (row.T < 0 || row.T >= horizonMs)
                continue;
            if (row.Id <= 0 || row.Id > uint.MaxValue)
                continue;
            var isGcd = row.Kind switch
            {
                "gcd" => true,
                "ogcd" => false,
                _ => (bool?)null,
            };
            if (isGcd is null)
                continue;
            casts.Add(new Cast(row.T, (uint)row.Id, isGcd.Value));
        }

        return casts;
    }

    /// <summary>
    /// 一条 parse 与它那次运行的对齐读账。纯函数：只读两侧施放表与视界。
    ///
    /// 对齐规则与 <see cref="IntentMatch"/> 的主读数一致：每个解析侧 RS 起点找**最近**的一个我们侧
    /// RS 起点，偏移小于容差才算对齐（等距取更早的起点，同输入逐位同输出）。未对齐的窗只计数、不参与
    /// 分子；我们侧多出来的窗同样只记数，不硬配给某个解析窗。
    /// </summary>
    public static Pair Compute(IReadOnlyList<Cast> parseCasts, IReadOnlyList<Cast> ourCasts, long horizonMs)
    {
        ArgumentNullException.ThrowIfNull(parseCasts);
        ArgumentNullException.ThrowIfNull(ourCasts);
        var parseStarts = RsStarts(parseCasts, horizonMs);
        var ourStarts = RsStarts(ourCasts, horizonMs);
        var alignedParse = new List<long>(parseStarts.Count);
        var alignedOur = new List<long>(parseStarts.Count);
        var pairs = new List<(long ParseStart, long OurStart)>(parseStarts.Count);
        foreach (var parseStart in parseStarts)
        {
            if (!TryNearest(ourStarts, parseStart, out var ourStart))
                continue;
            if (Math.Abs(ourStart - parseStart) >= IntentMatch.OffsetToleranceMs)
                continue;
            pairs.Add((parseStart, ourStart));
            alignedParse.Add(parseStart);
            if (!alignedOur.Contains(ourStart))
                alignedOur.Add(ourStart);
        }

        alignedOur.Sort();
        var parseTally = TallySide(parseCasts, alignedParse, horizonMs);
        var ourTally = TallySide(ourCasts, alignedOur, horizonMs);
        var windows = new List<Window>(pairs.Count);
        for (var index = 0; index < pairs.Count; index++)
        {
            var (parseStart, ourStart) = pairs[index];
            windows.Add(new Window(
                0,
                index + 1,
                parseStart,
                ourStart,
                ourStart - parseStart,
                parseTally.Segments[parseStart],
                ourTally.Segments[ourStart]));
        }

        return new Pair(
            windows,
            parseStarts.Count - alignedParse.Count,
            ourStarts.Count,
            parseTally.Totals,
            ourTally.Totals);
    }

    /// <summary>
    /// 报告聚合：解析侧每行各算一次；我们侧按 `RunId` **只算一次**（同长的两条 parse 复用同一次运行，
    /// 分母不能按 parse 行重复加）。我们侧的分子取该运行在所有 parse 行上对齐到的窗的并集，
    /// 同一个窗起点只加一次。
    /// </summary>
    public static Report Aggregate(IReadOnlyList<RowInput> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var parseTotals = Totals.Zero;
        var windows = new List<Window>(rows.Count * 4);
        var excludedParse = 0;
        var alignedWindows = 0;
        var runOrder = new List<int>();
        var runHorizon = new Dictionary<int, long>();
        var runCasts = new Dictionary<int, IReadOnlyList<Cast>>();
        var runMatched = new Dictionary<int, HashSet<long>>();
        var runRsWindows = new Dictionary<int, int>();
        var perParse = new List<RowTotals>(rows.Count);
        foreach (var row in rows)
        {
            ArgumentNullException.ThrowIfNull(row);
            var pair = Compute(row.Parse, row.Ours, row.HorizonMs);
            parseTotals += pair.Parse;
            perParse.Add(new RowTotals(row.Rank, row.RunId, pair.Parse, pair.Ours));
            excludedParse += pair.ExcludedParseWindows;
            alignedWindows += pair.Windows.Count;
            if (!runCasts.ContainsKey(row.RunId))
            {
                runOrder.Add(row.RunId);
                runHorizon[row.RunId] = row.HorizonMs;
                runCasts[row.RunId] = row.Ours;
                runMatched[row.RunId] = new HashSet<long>();
                runRsWindows[row.RunId] = pair.OurRsWindows;
            }

            foreach (var window in pair.Windows)
            {
                runMatched[row.RunId].Add(window.OurStartMs);
                windows.Add(window with { Run = row.RunId });
            }
        }

        var ourTotals = Totals.Zero;
        var excludedOur = 0;
        foreach (var runId in runOrder)
        {
            var matched = new List<long>(runMatched[runId]);
            matched.Sort();
            var tally = TallySide(runCasts[runId], matched, runHorizon[runId]);
            ourTotals += tally.Totals;
            excludedOur += runRsWindows[runId] - matched.Count;
        }

        // 固定口径与两个放浪神读数都是纯报告：只读同一批施放表，不参与上面任何一行读数。
        var fixedTotals = AcrossParseWindows(rows);
        var fixedWindows = 0;
        var songParse = SongBurst.Zero;
        var songOurs = SongBurst.Zero;
        var songCycleParse = new List<long>();
        var songCycleOurs = new List<long>();
        var songRuns = new HashSet<int>();
        foreach (var row in rows)
        {
            fixedWindows += RsStarts(row.Parse, row.HorizonMs).Count;
            songParse += SongOnBurst(row.Parse, row.HorizonMs);
            songCycleParse.AddRange(SongCycleStarts(row.Parse, row.HorizonMs));
            // 我们侧的存量按 RunId 只算一次：同长的 parse 复用同一次运行，不按行重复加。
            if (!songRuns.Add(row.RunId))
                continue;
            songOurs += SongOnBurst(row.Ours, row.HorizonMs);
            songCycleOurs.AddRange(SongCycleStarts(row.Ours, row.HorizonMs));
        }

        return new Report(
            AlignedWindowScope,
            Rule,
            PotencyWeight,
            rows.Count,
            runOrder.Count,
            alignedWindows,
            excludedParse,
            excludedOur,
            parseTotals,
            ourTotals,
            windows,
            perParse,
            fixedTotals.Parse,
            fixedTotals.Ours,
            fixedWindows,
            songParse,
            songOurs,
            songCycleParse,
            songCycleOurs);
    }

    /// <summary>
    /// 固定口径：窗集合**只由解析侧定义**——每一发解析侧猛者强击起 <see cref="RagingStrikesWindowMs"/> 毫秒，
    /// 不按两侧起点偏移筛，也不读对齐结果。解析侧自己的 BV/RF 窗口按与 <see cref="Compute"/> 相同的
    /// 重叠归属规则并进这一窗集合，两侧**共用同一份窗区间**，所以同一份分母定义下两个臂可比。
    ///
    /// 分母仍是"该侧在视界内的全部 GCD/oGCD 施放"（与对齐口径同一个 <see cref="Totals"/> 计数），
    /// RS/BV/RF 的施放照旧两侧都不进分子也不进分母。解析侧逐 parse 相加；我们侧按 `RunId` 只算一次。
    /// 纯函数：只读每行的两侧施放表与视界。
    /// </summary>
    public static (Totals Parse, Totals Ours) AcrossParseWindows(IReadOnlyList<RowInput> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var parseTotals = Totals.Zero;
        var runOrder = new List<int>();
        var runHorizon = new Dictionary<int, long>();
        var runCasts = new Dictionary<int, IReadOnlyList<Cast>>();
        var runWindows = new Dictionary<int, List<BuffWindow>>();
        foreach (var row in rows)
        {
            ArgumentNullException.ThrowIfNull(row);
            var windows = FixedWindows(row.Parse, row.HorizonMs);
            parseTotals += TallyAgainst(row.Parse, windows, row.HorizonMs);
            if (!runCasts.ContainsKey(row.RunId))
            {
                runOrder.Add(row.RunId);
                runHorizon[row.RunId] = row.HorizonMs;
                runCasts[row.RunId] = row.Ours;
                runWindows[row.RunId] = new List<BuffWindow>();
            }

            // 同一次运行被多条 parse 对上时取窗集合的并集：分母只加一次，分子也不漏任何一条 parse 的窗。
            runWindows[row.RunId].AddRange(windows);
        }

        var ourTotals = Totals.Zero;
        foreach (var runId in runOrder)
            ourTotals += TallyAgainst(runCasts[runId], runWindows[runId], runHorizon[runId]);
        return (parseTotals, ourTotals);
    }

    /// <summary>
    /// 一侧的爆发窗被放浪神覆盖的面积比例：该侧每一发猛者强击起 <see cref="RagingStrikesWindowMs"/> 毫秒，
    /// 与"唱放浪神的那一发起 + <see cref="SongWindowMs"/>"的并集求交，再除以爆发窗总长。
    /// 两侧各算各的：解析侧用它记录里的施放表，我们侧用那次运行的轨迹。窗不按视界裁剪（与对齐口径的窗同一条）。
    /// 纯函数；没有爆发窗时返回 <see cref="SongBurst.Zero"/>。
    /// </summary>
    public static SongBurst SongOnBurst(IReadOnlyList<Cast> casts, long horizonMs)
    {
        ArgumentNullException.ThrowIfNull(casts);
        var burstStarts = RsStarts(casts, horizonMs);
        if (burstStarts.Count == 0)
            return SongBurst.Zero;
        var songs = SongWindows(casts, horizonMs);
        var windowMs = 0L;
        var coveredMs = 0L;
        foreach (var start in burstStarts)
        {
            var end = start + RagingStrikesWindowMs;
            windowMs += end - start;
            coveredMs += CoveredBy(songs, start, end);
        }

        return new SongBurst(windowMs, coveredMs);
    }

    /// <summary>
    /// 一侧相邻两次放浪神起点的毫秒差（该侧施放表按起点升序后的相邻两发）。少于两发时返回空表；
    /// 它只看这一侧自己的歌轴，不做两侧配对——两侧歌数本来就可以不同。
    /// 纯函数；视界之外的放浪神不进表。
    /// </summary>
    public static IReadOnlyList<long> SongCycleStarts(IReadOnlyList<Cast> casts, long horizonMs)
    {
        ArgumentNullException.ThrowIfNull(casts);
        var starts = SongStarts(casts, horizonMs);
        if (starts.Count < 2)
            return Array.Empty<long>();
        var deltas = new long[starts.Count - 1];
        for (var index = 1; index < starts.Count; index++)
            deltas[index - 1] = starts[index] - starts[index - 1];
        return deltas;
    }

    /// <summary>JSON 块（camelCase）；加权版的标签写在顶层的 `weight` 与 `weightNote` 里。</summary>
    public static Dictionary<string, object?> Json(Report report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return new Dictionary<string, object?>
        {
            ["scope"] = report.Scope,
            ["rule"] = report.Rule,
            ["weight"] = report.Weight,
            ["weightNote"] = "weighted shares use BardActions.Of(action).BasePotency as a proxy; casts absent from BardActions carry weight 0",
            ["parses"] = report.Parses,
            ["runs"] = report.Runs,
            ["windows"] = new Dictionary<string, object?>
            {
                ["aligned"] = report.AlignedWindows,
                ["excludedParse"] = report.ExcludedParseWindows,
                ["excludedOurs"] = report.ExcludedOurWindows,
            },
            ["sides"] = new Dictionary<string, object?>
            {
                ["parse"] = TotalsJson(report.Parse),
                ["ours"] = TotalsJson(report.Ours),
            },
            // 两套口径并排：`paired` 是对齐口径（窗集合依赖我们自己的窗起点），`fixed` 是固定口径
            // （窗集合只由解析侧定义）。两边的 `denominator` 都是同一句分母定义，方便直接对照。
            ["paired"] = new Dictionary<string, object?>
            {
                ["scope"] = report.Scope,
                ["rule"] = report.Rule,
                ["denominator"] = "all GCD/oGCD casts of that side inside [0, durationMs); numerator = casts inside aligned parse/our windows only",
                ["windows"] = report.AlignedWindows,
                ["excludedParse"] = report.ExcludedParseWindows,
                ["excludedOurs"] = report.ExcludedOurWindows,
                ["parse"] = TotalsJson(report.Parse),
                ["ours"] = TotalsJson(report.Ours),
            },
            ["fixed"] = new Dictionary<string, object?>
            {
                ["scope"] = FixedScope,
                ["rule"] = FixedRule,
                ["denominator"] = "all GCD/oGCD casts of that side inside [0, durationMs); numerator = casts inside the parse-side window set only",
                ["windows"] = report.FixedWindows,
                ["parse"] = TotalsJson(report.FixedParse),
                ["ours"] = TotalsJson(report.FixedOurs),
            },
            ["song"] = new Dictionary<string, object?>
            {
                ["onBurst"] = new Dictionary<string, object?>
                {
                    ["rule"] = "share of each side's raging-strikes burst windows covered by wanderers-minuet (song window = minuet cast + 45000 ms)",
                    ["parse"] = SongBurstJson(report.SongOnBurstParse),
                    ["ours"] = SongBurstJson(report.SongOnBurstOurs),
                },
                ["cycleMs"] = new Dictionary<string, object?>
                {
                    ["rule"] = "delta in ms between adjacent wanderers-minuet starts of that side",
                    ["parse"] = report.SongCycleParse.ToArray(),
                    ["ours"] = report.SongCycleOurs.ToArray(),
                },
            },
            ["perParse"] = report.PerParse.Select(RowTotalsJson).ToArray(),
            ["perWindow"] = report.Windows.Select(WindowJson).ToArray(),
        };
    }

    /// <summary>给人看的短表（ASCII；占比按 InvariantCulture 格式化）。</summary>
    public static string Describe(Report report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var builder = new StringBuilder(1_024);
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  coverage (report only; scope={0}; denominator = all GCD/oGCD casts of that side inside [0, durationMs); weight={1}):",
            report.Scope,
            report.Weight));
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  {0,-6}{1,11}{2,11}{3,14}{4,14}{5,22}",
            "side", "rsGcd", "rsOgcd", "anyBuffGcd", "rsGcdByPot", "anyBuffGcdByPot"));
        AppendSide(builder, "parse", report.Parse);
        AppendSide(builder, "ours", report.Ours);
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  aligned windows={0}; excluded windows: parse={1} ours={2}",
            report.AlignedWindows,
            report.ExcludedParseWindows,
            report.ExcludedOurWindows));
        builder.AppendLine();
        builder.AppendLine("  fixed (denominator = parse windows)");
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  {0,-6}{1,11}{2,11}{3,14}{4,14}{5,22}",
            "side", "rsGcd", "rsOgcd", "anyBuffGcd", "rsGcdByPot", "anyBuffGcdByPot"));
        AppendSide(builder, "parse", report.FixedParse);
        AppendSide(builder, "ours", report.FixedOurs);
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  fixed windows={0} (each parse-side raging-strikes cast starts one {1} ms window; no offset filter; denominator = all GCD/oGCD casts of that side inside [0, durationMs))",
            report.FixedWindows,
            RagingStrikesWindowMs));
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  song on burst (wanderers-minuet coverage of each side's {0} ms raging-strikes windows): parse={1} ({2} of {3} ms) ours={4} ({5} of {6} ms)",
            RagingStrikesWindowMs,
            Pct(report.SongOnBurstParse.Share),
            report.SongOnBurstParse.CoveredMs,
            report.SongOnBurstParse.WindowMs,
            Pct(report.SongOnBurstOurs.Share),
            report.SongOnBurstOurs.CoveredMs,
            report.SongOnBurstOurs.WindowMs));
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  song cycle ms (adjacent wanderers-minuet starts): parse=[{0}] ours=[{1}]",
            JoinMs(report.SongCycleParse),
            JoinMs(report.SongCycleOurs)));
        return builder.ToString();
    }

    private static string JoinMs(IReadOnlyList<long> values) =>
        string.Join(",", values.Select(static value => value.ToString(CultureInfo.InvariantCulture)));

    private static void AppendSide(StringBuilder builder, string label, Totals totals) =>
        builder.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  {0,-6}{1,11}{2,11}{3,14}{4,14}{5,22}",
            label,
            Pct(totals.RsGcdShare),
            Pct(totals.RsOgcdShare),
            Pct(totals.AnyBuffGcdShare),
            Pct(totals.RsGcdShareByPotency),
            Pct(totals.AnyBuffGcdShareByPotency)));

    private static Dictionary<string, object?> TotalsJson(Totals totals) => new()
    {
        ["gcds"] = totals.Gcds,
        ["ogcds"] = totals.Ogcds,
        ["rsGcds"] = totals.RsGcds,
        ["rsOgcds"] = totals.RsOgcds,
        ["anyBuffGcds"] = totals.AnyBuffGcds,
        ["anyBuffOgcds"] = totals.AnyBuffOgcds,
        ["gcdPotency"] = Round(totals.GcdPotency),
        ["rsGcdPotency"] = Round(totals.RsGcdPotency),
        ["anyBuffGcdPotency"] = Round(totals.AnyBuffGcdPotency),
        ["rsGcdShare"] = Round(totals.RsGcdShare),
        ["rsOgcdShare"] = Round(totals.RsOgcdShare),
        ["anyBuffGcdShare"] = Round(totals.AnyBuffGcdShare),
        ["anyBuffOgcdShare"] = Round(totals.AnyBuffOgcdShare),
        ["rsGcdShareByPotency"] = Round(totals.RsGcdShareByPotency),
        ["anyBuffGcdShareByPotency"] = Round(totals.AnyBuffGcdShareByPotency),
    };

    private static Dictionary<string, object?> SongBurstJson(SongBurst song) => new()
    {
        ["windowMs"] = song.WindowMs,
        ["coveredMs"] = song.CoveredMs,
        ["share"] = Round(song.Share),
    };

    private static Dictionary<string, object?> RowTotalsJson(RowTotals row) => new()
    {
        ["rank"] = row.Rank,
        ["run"] = row.RunId,
        ["parse"] = TotalsJson(row.Parse),
        ["ours"] = TotalsJson(row.Ours),
    };

    private static Dictionary<string, object?> WindowJson(Window window) => new()
    {
        ["run"] = window.Run,
        ["window"] = window.Index,
        ["parseStartMs"] = window.ParseStartMs,
        ["ourStartMs"] = window.OurStartMs,
        ["offsetMs"] = window.OffsetMs,
        ["parse"] = SegmentJson(window.Parse),
        ["ours"] = SegmentJson(window.Ours),
    };

    private static Dictionary<string, object?> SegmentJson(Segment segment) => new()
    {
        ["rsStartMs"] = segment.RsStartMs,
        ["rsEndMs"] = segment.RsEndMs,
        ["windows"] = segment.Windows.Select(static window => new Dictionary<string, object?>
        {
            ["kind"] = window.Kind,
            ["startMs"] = window.StartMs,
            ["endMs"] = window.EndMs,
        }).ToArray(),
        ["rsGcds"] = segment.RsGcds,
        ["rsOgcds"] = segment.RsOgcds,
        ["anyBuffGcds"] = segment.AnyBuffGcds,
        ["anyBuffOgcds"] = segment.AnyBuffOgcds,
        ["rsGcdPotency"] = Round(segment.RsGcdPotency),
        ["anyBuffGcdPotency"] = Round(segment.AnyBuffGcdPotency),
    };

    // 一侧的完整读账：合计 + 每个已对齐窗起点对应的逐窗读账。
    private readonly record struct SideTally(
        Totals Totals,
        IReadOnlyDictionary<long, Segment> Segments);

    private static SideTally TallySide(
        IReadOnlyList<Cast> casts,
        IReadOnlyList<long> alignedStarts,
        long horizonMs)
    {
        var segments = new Dictionary<long, Segment>(alignedStarts.Count);
        var rsWindows = new List<BuffWindow>(alignedStarts.Count);
        var anyWindows = new List<BuffWindow>(alignedStarts.Count * 3);
        foreach (var start in alignedStarts)
        {
            var segment = BuildSegment(casts, start, horizonMs);
            segments[start] = segment;
            rsWindows.Add(segment.Windows[0]);
            foreach (var window in segment.Windows)
                anyWindows.Add(window);
        }

        var gcds = 0;
        var ogcds = 0;
        var rsGcds = 0;
        var rsOgcds = 0;
        var anyBuffGcds = 0;
        var anyBuffOgcds = 0;
        var gcdPotency = 0d;
        var rsGcdPotency = 0d;
        var anyBuffGcdPotency = 0d;
        foreach (var cast in casts)
        {
            if (cast.AtMs < 0 || cast.AtMs >= horizonMs)
                continue;
            if (IsBuffCast(cast.ActionId))
                continue;
            var potency = cast.IsGcd ? PotencyOf(cast.ActionId) : 0d;
            var inRs = InAny(rsWindows, cast.AtMs);
            var inAnyBuff = InAny(anyWindows, cast.AtMs);
            if (cast.IsGcd)
            {
                gcds++;
                gcdPotency += potency;
                if (inRs)
                {
                    rsGcds++;
                    rsGcdPotency += potency;
                }

                if (inAnyBuff)
                {
                    anyBuffGcds++;
                    anyBuffGcdPotency += potency;
                }
            }
            else
            {
                ogcds++;
                if (inRs)
                    rsOgcds++;
                if (inAnyBuff)
                    anyBuffOgcds++;
            }
        }

        return new SideTally(
            new Totals(
                gcds,
                ogcds,
                rsGcds,
                rsOgcds,
                anyBuffGcds,
                anyBuffOgcds,
                gcdPotency,
                rsGcdPotency,
                anyBuffGcdPotency),
            segments);
    }

    // 固定口径的窗集合：解析侧每一发 RS 起 20 秒；解析侧自己的 BV/RF 窗口只要与该 RS 窗有重叠就并进来
    // （与 `BuildSegment` 同一条归属规则）。窗集合只由解析侧产出，两侧共用它，所以两侧的窗区间逐位相同。
    // 同一个 BV/RF 窗可能同时压到两段 RS 窗，这里按键去重，不让它把分子加两遍。
    private static List<BuffWindow> FixedWindows(IReadOnlyList<Cast> parseCasts, long horizonMs)
    {
        var starts = RsStarts(parseCasts, horizonMs);
        var windows = new List<BuffWindow>(starts.Count * 3);
        if (starts.Count == 0)
            return windows;
        var seen = new HashSet<(string Kind, long StartMs, long EndMs)>();
        foreach (var start in starts)
        {
            var end = start + RagingStrikesWindowMs;
            AddFixedWindow(windows, seen, new BuffWindow(RsWindowKind, start, end));
            foreach (var cast in parseCasts)
            {
                if (cast.AtMs < 0 || cast.AtMs >= horizonMs)
                    continue;
                if (!TryBuffAction(cast.ActionId, out var action) || action == BardAction.RagingStrikes)
                    continue;
                var castEnd = cast.AtMs + BuffDurations[action];
                // 两个半开区间 [cast, castEnd) 与 [start, end) 有交集才并进这一窗集合。
                if (cast.AtMs >= end || castEnd <= start)
                    continue;
                AddFixedWindow(
                    windows,
                    seen,
                    new BuffWindow(BardActions.Of(action).Key.Value, cast.AtMs, castEnd));
            }
        }

        return windows;
    }

    private static void AddFixedWindow(
        List<BuffWindow> windows,
        HashSet<(string Kind, long StartMs, long EndMs)> seen,
        BuffWindow window)
    {
        if (seen.Add((window.Kind, window.StartMs, window.EndMs)))
            windows.Add(window);
    }

    // 一侧施放在**给定窗集合**里的计数（固定口径用）。分母与 `TallySide` 同一口径：该侧在视界内的
    // 全部 GCD/oGCD 施放；RS/BV/RF 的施放本身两侧都不进分子也不进分母。
    private static Totals TallyAgainst(
        IReadOnlyList<Cast> casts,
        IReadOnlyList<BuffWindow> fixedWindows,
        long horizonMs)
    {
        var rsWindows = new List<BuffWindow>(fixedWindows.Count);
        foreach (var window in fixedWindows)
        {
            if (string.Equals(window.Kind, RsWindowKind, StringComparison.Ordinal))
                rsWindows.Add(window);
        }

        var gcds = 0;
        var ogcds = 0;
        var rsGcds = 0;
        var rsOgcds = 0;
        var anyBuffGcds = 0;
        var anyBuffOgcds = 0;
        var gcdPotency = 0d;
        var rsGcdPotency = 0d;
        var anyBuffGcdPotency = 0d;
        foreach (var cast in casts)
        {
            if (cast.AtMs < 0 || cast.AtMs >= horizonMs)
                continue;
            if (IsBuffCast(cast.ActionId))
                continue;
            var potency = cast.IsGcd ? PotencyOf(cast.ActionId) : 0d;
            var inRs = InAny(rsWindows, cast.AtMs);
            var inAnyBuff = InAny(fixedWindows, cast.AtMs);
            if (cast.IsGcd)
            {
                gcds++;
                gcdPotency += potency;
                if (inRs)
                {
                    rsGcds++;
                    rsGcdPotency += potency;
                }

                if (inAnyBuff)
                {
                    anyBuffGcds++;
                    anyBuffGcdPotency += potency;
                }
            }
            else
            {
                ogcds++;
                if (inRs)
                    rsOgcds++;
                if (inAnyBuff)
                    anyBuffOgcds++;
            }
        }

        return new Totals(
            gcds,
            ogcds,
            rsGcds,
            rsOgcds,
            anyBuffGcds,
            anyBuffOgcds,
            gcdPotency,
            rsGcdPotency,
            anyBuffGcdPotency);
    }

    // 一侧的放浪神起点（放浪神是 oGCD，`FromTrace` / `FromRecordedCasts` 都会把它留在施放表里）。
    private static List<long> SongStarts(IReadOnlyList<Cast> casts, long horizonMs)
    {
        var starts = new List<long>(4);
        foreach (var cast in casts)
        {
            if (cast.AtMs < 0 || cast.AtMs >= horizonMs)
                continue;
            if (cast.ActionId != MinuetActionId)
                continue;
            starts.Add(cast.AtMs);
        }

        starts.Sort();
        return starts;
    }

    // 放浪神窗口的并集：每发起 [start, start + 45 000)。两发挨得近时窗口会重叠，先合并再求交，
    // 免得同一段覆盖被算两遍导致比例超过 1。
    private static List<(long Start, long End)> SongWindows(IReadOnlyList<Cast> casts, long horizonMs)
    {
        var starts = SongStarts(casts, horizonMs);
        var merged = new List<(long Start, long End)>(starts.Count);
        foreach (var start in starts)
        {
            var end = start + SongWindowMs;
            if (merged.Count == 0 || start > merged[^1].End)
            {
                merged.Add((start, end));
                continue;
            }

            if (end > merged[^1].End)
                merged[^1] = (merged[^1].Start, end);
        }

        return merged;
    }

    // 半开区间 [start, end) 落在并集窗口里的毫秒数。
    private static long CoveredBy(IReadOnlyList<(long Start, long End)> windows, long start, long end)
    {
        var total = 0L;
        foreach (var window in windows)
        {
            var from = Math.Max(start, window.Start);
            var to = Math.Min(end, window.End);
            if (to > from)
                total += to - from;
        }

        return total;
    }

    // 一个爆发段：RS 窗口 [start, start + RS 时长)。BV / RF 的窗口只要与这条 RS 窗口有时间重叠，
    // 就归进这一段——这份数据里 BV/RF 常在 RS 前一两秒按下，按"RS 之后"归属会错挂到上一段。
    // 窗口终点不裁剪到 RS 窗口尾：BV/RF 的真实窗口可以越过它，越过的那段照样算覆盖。
    private static Segment BuildSegment(
        IReadOnlyList<Cast> casts,
        long start,
        long horizonMs)
    {
        var rsDuration = BuffDurations[BardAction.RagingStrikes];
        var rsWindow = new BuffWindow(
            BardActions.Of(BardAction.RagingStrikes).Key.Value,
            start,
            start + rsDuration);
        var extra = new List<BuffWindow>(2);
        foreach (var cast in casts)
        {
            if (cast.AtMs < 0 || cast.AtMs >= horizonMs)
                continue;
            if (!TryBuffAction(cast.ActionId, out var action) || action == BardAction.RagingStrikes)
                continue;
            var endMs = cast.AtMs + BuffDurations[action];
            // 两个半开区间 [cast, end) 与 [start, rsEnd) 有交集才归这一段。
            if (cast.AtMs >= rsWindow.EndMs || endMs <= start)
                continue;
            extra.Add(new BuffWindow(
                BardActions.Of(action).Key.Value,
                cast.AtMs,
                endMs));
        }

        extra.Sort(static (left, right) =>
        {
            var byStart = left.StartMs.CompareTo(right.StartMs);
            return byStart != 0 ? byStart : string.CompareOrdinal(left.Kind, right.Kind);
        });
        var windows = new List<BuffWindow>(1 + extra.Count) { rsWindow };
        windows.AddRange(extra);

        var rsGcds = 0;
        var rsOgcds = 0;
        var anyBuffGcds = 0;
        var anyBuffOgcds = 0;
        var rsGcdPotency = 0d;
        var anyBuffGcdPotency = 0d;
        foreach (var cast in casts)
        {
            if (cast.AtMs < 0 || cast.AtMs >= horizonMs)
                continue;
            if (IsBuffCast(cast.ActionId))
                continue;
            var inRs = InAny([rsWindow], cast.AtMs);
            var inAnyBuff = InAny(windows, cast.AtMs);
            if (!inAnyBuff)
                continue;
            var potency = cast.IsGcd ? PotencyOf(cast.ActionId) : 0d;
            if (cast.IsGcd)
            {
                if (inRs)
                {
                    rsGcds++;
                    rsGcdPotency += potency;
                }

                anyBuffGcds++;
                anyBuffGcdPotency += potency;
            }
            else
            {
                if (inRs)
                    rsOgcds++;
                anyBuffOgcds++;
            }
        }

        return new Segment(
            start,
            rsWindow.EndMs,
            windows,
            rsGcds,
            rsOgcds,
            anyBuffGcds,
            anyBuffOgcds,
            rsGcdPotency,
            anyBuffGcdPotency);
    }

    private static List<long> RsStarts(IReadOnlyList<Cast> casts, long horizonMs)
    {
        var starts = new List<long>(4);
        foreach (var cast in casts)
        {
            if (cast.AtMs < 0 || cast.AtMs >= horizonMs)
                continue;
            if (cast.ActionId != RsActionId)
                continue;
            starts.Add(cast.AtMs);
        }

        starts.Sort();
        return starts;
    }

    // 最近的起点；等距时取更早的那个（与 `IntentMatch.NearestStart` 同一条兜底）。
    private static bool TryNearest(IReadOnlyList<long> starts, long target, out long nearest)
    {
        if (starts.Count == 0)
        {
            nearest = 0;
            return false;
        }

        nearest = starts[0];
        var bestDelta = Math.Abs(nearest - target);
        for (var index = 1; index < starts.Count; index++)
        {
            var candidate = starts[index];
            var delta = Math.Abs(candidate - target);
            if (delta < bestDelta || (delta == bestDelta && candidate < nearest))
            {
                nearest = candidate;
                bestDelta = delta;
            }
        }

        return true;
    }

    private static bool InAny(IReadOnlyList<BuffWindow> windows, long atMs)
    {
        foreach (var window in windows)
        {
            if (atMs >= window.StartMs && atMs < window.EndMs)
                return true;
        }

        return false;
    }

    private static bool IsBuffCast(uint actionId) => BuffActionIds.Contains(actionId);

    private static bool TryBuffAction(uint actionId, out BardAction action)
    {
        foreach (var (candidate, _) in BuffActions)
        {
            if (BardActions.Of(candidate).CanonicalId != actionId)
                continue;
            action = candidate;
            return true;
        }

        action = default;
        return false;
    }

    private static double PotencyOf(uint actionId) =>
        BardActions.TryFindByCanonicalId(actionId, out var action)
            ? BardActions.Of(action).BasePotency
            : 0d;

    private static Dictionary<BardAction, long> BuildDurations()
    {
        var durations = new Dictionary<BardAction, long>(BuffActions.Length);
        foreach (var (action, statusId) in BuffActions)
        {
            var actionId = BardActions.Of(action).CanonicalId;
            long? found = null;
            foreach (var spec in SimulatedActionSpecs.BardDefaults)
            {
                if (spec.ActionId != actionId || spec.AppliedStatuses is null)
                    continue;
                foreach (var applied in spec.AppliedStatuses)
                {
                    if (applied.StatusId != statusId)
                        continue;
                    found = applied.DurationMs;
                    break;
                }

                if (found.HasValue)
                    break;
            }

            if (found is null)
            {
                throw new InvalidOperationException(string.Format(
                    CultureInfo.InvariantCulture,
                    "SimulatedActionSpecs.BardDefaults has no duration for status {0} on action {1}.",
                    statusId,
                    actionId));
            }

            durations[action] = found.Value;
        }

        return durations;
    }

    private static HashSet<uint> BuildBuffActionIds()
    {
        var ids = new HashSet<uint>(BuffActions.Length);
        foreach (var (action, _) in BuffActions)
            ids.Add(BardActions.Of(action).CanonicalId);
        return ids;
    }

    private static string Pct(double value) =>
        (100d * value).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static double Round(double value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);
}
