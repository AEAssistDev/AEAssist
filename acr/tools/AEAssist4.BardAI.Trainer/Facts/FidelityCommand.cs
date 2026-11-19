using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 事件级保真度（schema `brd-fidelity-v2`）：把参考集里的日志施法/状态事件重放进模拟世界，
/// 逐事件对账 cast、DoT 窗口与 buff 区间，读 `config/fidelity-thresholds.json` 判门。
///
/// 三条输入纪律：
///  * 不读墙钟：`--generated-on=YYYY-MM-DD` 必填，同输入两跑逐字节相同；
///  * 不猜：阈值文件缺副本 / 有未知字段 / 值越界一律退出码 2，不退回默认值；
///  * 缺日志事件的 parse 只从 DoT/buff 分母里排除并逐条写原因，不补 0（cast 仍可测）。
///
/// 门：任一条实测率低于该副本阈值 → 退出码 1；`--report-only` 只测量不判红（报告里 `passed` 写 null、
/// `gate` 写 `off`，绝不写 `true`）。参数 / 数据文件坏 → 退出码 2。
/// </summary>
public static class FidelityCommand
{
    /// <summary>报告 schema（v2：cast/DoT 窗口/buff/控制组/归因）。</summary>
    public const string Schema = "brd-fidelity-v2";

    /// <summary>`--all` 的汇总 schema。</summary>
    public const string SummarySchema = "brd-fidelity-summary-v1";

    /// <summary>报告默认目录（相对仓库根）。</summary>
    public const string DefaultOutputDirectory = "artifacts/reports/fidelity";

    /// <summary>单集模式的默认集。</summary>
    public const string DefaultSet = "reference";

    /// <summary>`--all` 跑的三份参考集（与 `BardThresholdsCalculator.DefaultFightMap` 的键同一组）。</summary>
    public static readonly IReadOnlyList<string> AllSets = ["reference", "reference-101", "reference-102"];

    /// <summary>首轮预设阈值（报告里 `initial` 的来源；当前生效值仍在阈值文件里，尚未重定）。</summary>
    public const double InitialCastThreshold = 0.99;

    /// <summary>DoT 首轮预设阈值。</summary>
    public const double InitialDotThreshold = 0.95;

    /// <summary>buff 首轮预设阈值。</summary>
    public const double InitialBuffThreshold = 0.95;

    /// <summary>damage 段的离散度上限（沿用 `FflogsReplayTests`；暂不判门）。</summary>
    public const double DamageSpreadThreshold = 0.5;

    /// <summary>buff 门只看这一个状态（141 Battle Voice）；其余歌 buff 没有可靠日志覆盖。</summary>
    public const uint BuffGateStatus = 141;

    /// <summary>三首歌的状态 id：只作诊断，不进 buff 门。</summary>
    public static readonly IReadOnlyList<uint> SongStatuses = [2_216, 2_217, 2_218];

    // 重定规则里的 2.0 个百分点余量（与 `docs/contracts/brd-fidelity-v1.md` 同一条；加 1e-9 吸收浮点末位）。
    private const double RecalibrationMargin = 0.02;

    private const string Mode = "forced-timed replay (no readiness wait, 500 ms queue acceptance, 20 ms step)";

    // 报告对 DoT 覆盖面的固定说明：单目标重放测不到副目标 DoT，m2s 的率不能拿去和事件级保真的单目标横杆比。
    private const string DotScope =
        "rate = passed on-target windows / on-target windows with at least one log tick; windows on a second boss actor "
        + "or on adds are excluded from the gate and reported under dot.coverage (excludedShare is the excluded window "
        + "share). The replay always targets one actor, so m2s's off-target DoT windows cannot be compared with the "
        + "single-target bar in B6 section 6.";

    private const string SongCoverage =
        "songs 2216/2217/2218 are diagnostics only: the world applies them on every song cast, while the log records "
        + "applybuff only when the bard can see it (12-25 log intervals vs about 66 world intervals). Their rates are "
        + "reported for attribution, never gated.";

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    // 明确测不了 / 只能部分测的项：写进报告，不静默当成 0。
    private static readonly IReadOnlyList<string> HarnessLimits =
    [
        "dot: the replay always targets the single main target, so DoTs on adds cannot be reproduced; windows on non-boss targets are excluded from the gate and counted under dot.coverage (m2s cannot be compared to the single-target bar)",
        "buff: only status 141 (Battle Voice) is gated, because it is the only buff with reliable log coverage; songs 2216/2217/2218 are diagnostics under buff.diagnostics. The world applies self buffs when the action is submitted, while the log's applybuff for Battle Voice lands up to ~666 ms later; Battle Voice casts rejected by the animation lock (queue acceptance only waits 500 ms) leave no world interval at all",
        "damage: m1s/m2s reference sequences carry ADps=0 (v2 import), so DamageDealt / (aDPS * duration) is unmeasured there, not failed",
        "gauge (soul voice / repertoire): v2 gauge events are not an event-level comparison; needs a world probe before B7",
        "party buffs applied by teammates: environment, owned by C3, excluded from the buff denominator and reported as unmodelled",
    ];

    /// <summary>入口。参数/文件错误在本层收敛成退出码 2，不把栈打给用户。</summary>
    public static int Run(string[] args) => Run(args, repositoryRoot: null);

    /// <summary>入口（测试可注入仓库根，方便用临时目录跑完整的命令链）。</summary>
    internal static int Run(string[] args, string? repositoryRoot)
    {
        try
        {
            return RunCore(args, repositoryRoot);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException
                                              or IOException or DirectoryNotFoundException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static int RunCore(string[] args, string? repositoryRoot)
    {
        string? set = null;
        string? fight = null;
        string? generatedOn = null;
        string? thresholdsPath = null;
        string? output = null;
        string? castLedgerPath = null;
        var all = false;
        var reportOnly = false;
        foreach (var argument in args)
        {
            if (argument.StartsWith("--set=", StringComparison.Ordinal))
            {
                set = argument["--set=".Length..];
                continue;
            }

            if (argument.StartsWith("--fight=", StringComparison.Ordinal))
            {
                fight = argument["--fight=".Length..];
                continue;
            }

            if (argument.StartsWith("--generated-on=", StringComparison.Ordinal))
            {
                generatedOn = argument["--generated-on=".Length..];
                continue;
            }

            if (argument.StartsWith("--thresholds=", StringComparison.Ordinal))
            {
                thresholdsPath = argument["--thresholds=".Length..];
                continue;
            }

            if (argument.StartsWith("--out=", StringComparison.Ordinal))
            {
                output = argument["--out=".Length..];
                continue;
            }

            if (string.Equals(argument, "--all", StringComparison.Ordinal))
            {
                all = true;
                continue;
            }

            // 行级对账表：单独一份 JSONL 落点，与报告同源但不同文件。
            // 不做成报告里的一个数组，是因为它逐条事件、每场几万行——塞进被棘轮读的
            // `artifacts/reports/fidelity/*.json` 会让那份报告的 diff 没法读，也会让
            // `FidelityGateTests` 的"两跑字节相同"变成两跑几百 KB 逐行比对。
            if (argument.StartsWith("--cast-ledger=", StringComparison.Ordinal))
            {
                castLedgerPath = argument["--cast-ledger=".Length..];
                continue;
            }

            if (string.Equals(argument, "--report-only", StringComparison.Ordinal))
            {
                reportOnly = true;
                continue;
            }

            throw new ArgumentException($"unknown 'fidelity' option '{argument}'.");
        }

        var generated = RequireGeneratedOn(generatedOn);
        if (all && (set is not null || fight is not null))
            throw new ArgumentException("--all cannot be combined with --set or --fight.");
        // `--all` 写三份固定落点 + summary，一个 --out 只能覆盖其中一份，语义不成立：直接拒绝。
        if (all && output is not null)
            throw new ArgumentException("--all writes fixed report paths and cannot be combined with --out.");
        // 行级对账表同理：`--all` 会测三场，一个路径写三份会互相覆盖。
        if (all && castLedgerPath is not null)
            throw new ArgumentException("--all writes fixed report paths and cannot be combined with --cast-ledger.");

        // 产物与参考序列都按宿主 `artifacts/` 解析（单仓开发时 ACR 根在 `acr/`，产物树在宿主根）；
        // 门槛跟着 ACR 半边走，留在 ACR 的 `config/`。
        var root = repositoryRoot is null ? RepositoryRoot.ArtifactParent : Path.GetFullPath(repositoryRoot);
        var thresholdsPathResolved = repositoryRoot is null
            ? RepositoryRoot.Resolve(string.IsNullOrWhiteSpace(thresholdsPath) ? FidelityThresholds.DefaultPath : thresholdsPath)
            : ResolveUnder(root, thresholdsPath, FidelityThresholds.DefaultPath);
        var thresholdsFile = FidelityThresholds.Load(thresholdsPathResolved);
        var thresholdsSource = RepositoryPath.Display(thresholdsPathResolved);
        var thresholdsHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(thresholdsPathResolved)))
            .ToLowerInvariant();

        if (!all)
        {
            var singleSet = set ?? DefaultSet;
            if (!BardThresholdsCalculator.DefaultFightMap.ContainsKey(singleSet))
            {
                throw new ArgumentException(
                    $"unknown fidelity set '{singleSet}' (known: {string.Join('|', AllSets)}).");
            }

            var singleFight = fight ?? BardThresholdsCalculator.DefaultFightMap[singleSet];
            if (!FidelityThresholds.FightNames.Contains(singleFight, StringComparer.Ordinal))
                throw new ArgumentException($"unknown fight '{singleFight}'.");
            var thresholds = thresholdsFile.For(singleFight);
            var measurement = FidelityFightRunner.Measure(
                new FidelityFightRequest(root, singleSet, singleFight, thresholds));
            var report = BuildReport(measurement, thresholdsFile, thresholdsSource, thresholdsHash, generated, reportOnly);
            var path = output is null
                ? Path.Combine(root, DefaultOutputDirectory, singleFight + ".json")
                : ResolveUnder(root, output, output);
            WriteJson(path, report);
            if (castLedgerPath is not null)
            {
                var ledgerPath = ResolveUnder(root, castLedgerPath, castLedgerPath);
                WriteCastLedger(ledgerPath, measurement);
                Console.WriteLine($"  cast-ledger={RepositoryPath.Display(ledgerPath)}"
                                  + $" rows={measurement.CastLedger.Count}");
            }

            PrintFight(measurement, thresholds, reportOnly);
            Console.WriteLine($"  report={RepositoryPath.Display(path)}");
            return Gate(measurement, thresholds, reportOnly) == "fail" ? 1 : 0;
        }

        // 写任何报告之前先确认三份阈值都在：否则会先写掉前两份，第三份才抛错，留下半套证据。
        foreach (var currentSet in AllSets)
            _ = thresholdsFile.For(BardThresholdsCalculator.DefaultFightMap[currentSet]);

        var summaries = new List<FidelitySummaryRow>(AllSets.Count);
        var failed = false;
        foreach (var currentSet in AllSets)
        {
            var currentFight = BardThresholdsCalculator.DefaultFightMap[currentSet];
            var thresholds = thresholdsFile.For(currentFight);
            var measurement = FidelityFightRunner.Measure(
                new FidelityFightRequest(root, currentSet, currentFight, thresholds));
            var report = BuildReport(measurement, thresholdsFile, thresholdsSource, thresholdsHash, generated, reportOnly);
            var path = Path.Combine(root, DefaultOutputDirectory, currentFight + ".json");
            WriteJson(path, report);
            PrintFight(measurement, thresholds, reportOnly);
            Console.WriteLine($"  report={RepositoryPath.Display(path)}");
            var gate = Gate(measurement, thresholds, reportOnly);
            failed |= gate == "fail";
            summaries.Add(new FidelitySummaryRow(currentSet, currentFight, measurement, thresholds, gate,
                RepositoryPath.Display(path)));
        }

        var summaryPath = Path.Combine(root, DefaultOutputDirectory, "summary.json");
        var overallGate = reportOnly ? "off" : failed ? "fail" : "pass";
        WriteJson(summaryPath, BuildSummary(summaries, thresholdsFile, thresholdsSource, thresholdsHash, generated,
            reportOnly, overallGate));
        Console.WriteLine();
        PrintSummaryTable(summaries, thresholdsFile, reportOnly);
        Console.WriteLine($"  summary={RepositoryPath.Display(summaryPath)}");
        return overallGate == "fail" ? 1 : 0;
    }

    // 单条实测率的门：没有可测样本也算失败（"没测到"不能写成"通过"）。
    private static bool Passes(int matched, int total, double threshold) => total > 0 && Rate(matched, total) >= threshold;

    // report-only 不判门（`gate=off`），其余按三条实测率给 pass/fail。buff 只算 141。
    private static string Gate(FidelityFightMeasurement measurement, FidelityFightThresholds thresholds, bool reportOnly)
    {
        if (reportOnly)
            return "off";
        var gateBuff = BuffGateRow(measurement);
        var cast = Passes(measurement.Cast.Matched, measurement.Cast.Total, thresholds.Cast);
        var dot = Passes(measurement.Dot.Passed, measurement.Dot.Windows, thresholds.Dot);
        var buff = Passes(gateBuff.Matched, gateBuff.Anchored, thresholds.Buff);
        return cast && dot && buff ? "pass" : "fail";
    }

    internal static object BuildReport(
        FidelityFightMeasurement measurement,
        FidelityThresholds thresholdsFile,
        string thresholdsSource,
        string thresholdsHash,
        string generatedOn,
        bool reportOnly)
    {
        var thresholds = thresholdsFile.For(measurement.Fight);
        var gateBuff = BuffGateRow(measurement);
        var songs = SongRows(measurement);
        var dotRate = Rate(measurement.Dot.Passed, measurement.Dot.Windows);
        var totalDotWindows = measurement.Dot.Windows + measurement.Dot.OffTargetWindows;
        return new
        {
            schema = Schema,
            fight = measurement.Fight,
            set = measurement.Set,
            generatedOn,
            mode = Mode,
            reportOnly,
            gate = Gate(measurement, thresholds, reportOnly),
            definitions = new
            {
                cast = "canonical arm = ProcScriptDeriver + DirectWorldReplay 500 ms queue acceptance, 20 ms step; one-to-one greedy by (actionId, lane) with |executedAtMs - logAtMs| <= 100 ms; rate = matched / log mapped casts (GCD + oGCD)",
                strictCast = "R1.4 certification lane, separate from the ratchet above. One-to-one by (actionId, lane, target); a log cast on the boss never matches a world cast on an add or on the player. Both sides report their own denominator: recall = matched / log events, precision = matched / world events, missRate = (missing on both sides) / (log + world). Item / unmapped / target-less rows are excluded explicitly under parses[].strict.excluded instead of silently leaving the denominator. The time tolerance is |executedAtMs - logAtMs| <= 100 ms against cast start; no per-parse offset search is permitted, only one calibration-frozen global offset",
                directArm = "same replay without the proc script; attribution only, never the gate",
                dotWindow = "window = [apply/refresh debuff event time, earliest of next same-status same-target event / removedebuff / fight end); only windows on the parse's boss actor count; a window with zero log ticks is excluded from the denominator and reported as dot.emptyWindows; pass iff |worldTicks - logTicks| <= 1 AND at least (logTicks - 1) log ticks pair one-to-one with a world tick within 100 ms; rate = passed windows / windows",
                dotScope = DotScope,
                dotOffTarget = "windows on a target this window rate does not count are reported separately under dot.coverage and excluded from the rate: the second boss (counted only when SECOND_TARGET is not 0, which is the default) and the add actors a parse's three add slots do not cover. The slot mechanics are exact, so what is left here is the measurement scope of dot-windows-main-target, not a quality verdict: set SECOND_TARGET=0 to see the single-slot scope, in which every DoT cast lands on the main boss and a chunk of applies the log attributes to the other boss is given to the main target for free. The reason string under dot.offTarget carries the measured numbers",
                dotGlobalRecall = "secondary diagnostic: all log DoT ticks vs all world DoT ticks, one-to-one by (status, 100 ms)",
                dotShift400 = "negative control: the canonical arm's own world DoT windows and ticks, with every world tick shifted +400 ms; the rate must fall below the fight's DoT threshold",
                dotShift50 = "positive control: the same windows and ticks with every world tick shifted +50 ms (inside the 100 ms tolerance); the rate must stay >= 99 %",
                buff = "gate status = 141 (Battle Voice) only. start = the applying cast time (world start vs the log cast-anchor, |delta| <= 300 ms); end = duration equality (world on-duration vs log removebuff - applybuff, |delta| <= 300 ms). The absolute applybuff/removebuff times are NOT the gate: their start/end deltas are diagnostics under buff.rawDiagnostic. Songs 2216/2217/2218 are diagnostics under buff.diagnostics because the log does not record their applybuff reliably",
                damage = "per-parse DamageDealt / (aDPS * duration) ratio per arm; the <50 % spread is reported but not gated this round; ADps=0 means unmeasured, never 0 spread",
                identity = "canonical accepted attempts are fed back as the log (times = executed times); cast and DoT must both be >= 99 %",
                shift300 = "every cast time shifted by +300 ms against the original log; cast must fall below the fight cast threshold",
                gcd = "median of log GCD intervals in [1500, 3500] ms; null when < 10 samples",
            },
            thresholds = new
            {
                schema = FidelityThresholds.SchemaName,
                version = thresholdsFile.Version,
                generatedOn = thresholdsFile.GeneratedOn,
                source = thresholdsSource,
                hash = thresholdsHash,
                cast = MetricThreshold("cast", measurement.Cast.Matched, measurement.Cast.Total, thresholds.Cast,
                    InitialCastThreshold, reportOnly),
                dot = MetricThreshold("dot", measurement.Dot.Passed, measurement.Dot.Windows, thresholds.Dot,
                    InitialDotThreshold, reportOnly),
                buff = MetricThreshold("buff", gateBuff.Matched, gateBuff.Anchored, thresholds.Buff,
                    InitialBuffThreshold, reportOnly),
                damageSpread = new
                {
                    value = DamageSpreadThreshold,
                    measured = measurement.DamageCanonical.Spread,
                    n = measurement.DamageCanonical.N,
                    gated = false,
                    passed = (bool?)null,
                    note = "not gated this round: the plan's <50 % dispersion was defined on the old scheduler arm and is not comparable to the canonical arm; no gate honours this value",
                },
            },
            casts = new
            {
                n = measurement.Cast.Total,
                skipped = measurement.CastSkipped,
                note = "skipped counts mapped GCD+oGCD log casts whose action the world table cannot execute; they stay in n (the denominator is unchanged this round). Items/unmapped rows are outside n and are only listed under reasons",
                canonical = CastBlock(measurement.Cast),
                direct = CastBlock(measurement.Direct),
                // 严格认证口径也是 cast 的一个视角：与 canonical / direct 并列放在 casts 下，
                // 因为它的分母就是 cast 行，不是另一件事。
                strict = new
                {
                    matched = measurement.Strict.Matched,
                    logTotal = measurement.Strict.LogTotal,
                    worldTotal = measurement.Strict.WorldTotal,
                    recall = measurement.Strict.Recall,
                    precision = measurement.Strict.Precision,
                    missRate = measurement.Strict.MissRate,
                    unmatchedLog = measurement.Strict.UnmatchedLog.Count,
                    unmatchedWorld = measurement.Strict.UnmatchedWorld.Count,
                    excluded = measurement.Strict.Excluded.Count,
                },
                // 逐发因果的证据质量：这把 cast / buff 读数的"世界为什么没发那一发"从猜测
                // 变成可以逐档核对的东西。`ambiguous`/`unmatched` 非零说明日志本身说不出
                // 那一发的原因动作，不是世界漏了——这个区分必须显式可见。
                procGrants = new
                {
                    total = measurement.ProcGrants.Total,
                    causal = measurement.ProcGrants.Causal,
                    packetExact = measurement.ProcGrants.PacketExact,
                    singleEvidence = measurement.ProcGrants.SingleEvidence,
                    ambiguous = measurement.ProcGrants.Ambiguous,
                    unmatched = measurement.ProcGrants.Unmatched,
                    unattributedShare = measurement.ProcGrants.UnattributedShare,
                    note = "packetExact = the buff's packetID and extraAbility point at the same cast; singleEvidence = only one of the two routes resolved; ambiguous/unmatched produce NO grant (we refuse to guess a cause by looking at the nearest cast)",
                },
            },
            dot = new
            {
                n = measurement.Dot.Windows,
                emptyWindows = measurement.Dot.EmptyWindows,
                passedWindows = measurement.Dot.Passed,
                passed = reportOnly ? (bool?)null : measurement.Dot.Windows > 0 && dotRate >= thresholds.Dot,
                rate = dotRate,
                scope = DotScope,
                coverage = new
                {
                    onTargetWindows = measurement.Dot.Windows,
                    totalWindows = totalDotWindows,
                    offTargetWindows = measurement.Dot.OffTargetWindows,
                    onTargetTicks = measurement.Dot.LogTicks,
                    offTargetTicks = measurement.Dot.OffTargetLogTicks,
                    excludedShare = totalDotWindows <= 0
                        ? 0d
                        : (double)measurement.Dot.OffTargetWindows / totalDotWindows,
                },
                failures = new
                {
                    coverageShortfall = measurement.Dot.CoverageDeficit,
                    coverageExcess = measurement.Dot.CoverageExcess,
                    timing = measurement.Dot.Timing,
                },
                tickCountDelta = measurement.Dot.TickCountDelta.Select(bucket => new
                {
                    delta = bucket.Delta,
                    windows = bucket.Count,
                }).ToArray(),
                logTicks = measurement.Dot.LogTicks,
                worldTicks = measurement.Dot.WorldTicks,
                worldTickRatio = measurement.Dot.LogTicks == 0
                    ? 0d
                    : (double)measurement.Dot.WorldTicks / measurement.Dot.LogTicks,
                globalRecall = Rate(measurement.Dot.GlobalMatchedTicks, measurement.Dot.LogTicks),
                globalMatched = measurement.Dot.GlobalMatchedTicks,
                applies = new
                {
                    log = measurement.DotApplies.Log,
                    world = measurement.DotApplies.World,
                    rejectedCasts = measurement.DotApplies.RejectedCasts,
                    note = "the world only applies a DoT when its cast is accepted; rejected DoT casts open no window and are the shortfall source",
                },
                excess = new
                {
                    ticksInUntargetable = measurement.Dot.ExcessTicksInUntargetable,
                    note = "world DoT ticks that fall inside FightWindow.Untargetable segments; the log has no ticks while the target is away",
                },
                offTarget = new
                {
                    windows = measurement.Dot.OffTargetWindows,
                    logTicks = measurement.Dot.OffTargetLogTicks,
                    otherBossWindows = measurement.Dot.OffTargetBossWindows,
                    otherBossLogTicks = measurement.Dot.OffTargetBossLogTicks,
                    addsWindows = measurement.Dot.OffTargetOtherWindows,
                    addsLogTicks = measurement.Dot.OffTargetOtherLogTicks,
                    measured = false,
                    reason = "a window on a target that this window rate does not count is reported here instead of being counted against the world. The add slots (TrainingWorld.AddTargetObjectIds = 9/10/11) and the second-boss slot (TrainingWorld.SecondaryTargetObjectId = 8, on unless SECOND_TARGET=0) both route exactly, so the replay CAN express most of these; what is left here is the part it structurally cannot reach plus, when SECOND_TARGET=0, every window on the second boss. It is a three-add-slot world: one parse's add DoT windows can span two or three different actors (60 parses: 20 with none, 13 with one, 24 with two, 3 with three), and on that sample the three ranked actors cover 100% of the add windows, so what stays outside is the residue of a parse that reaches for more actors than there are slots. The all-target scope that does count them is under dot.allTargets; this window rate (dot-windows-main-target) keeps the main-target denominator it has always had. See docs/ai-acr/negative-results.md sections 39 / 48 / 49 / 52 / 54",
                },
                allTargets = new
                {
                    n = measurement.DotAll.Windows,
                    emptyWindows = measurement.DotAll.EmptyWindows,
                    passedWindows = measurement.DotAll.Passed,
                    rate = Rate(measurement.DotAll.Passed, measurement.DotAll.Windows),
                    logTicks = measurement.DotAll.LogTicks,
                    worldTicks = measurement.DotAll.WorldTicks,
                    matchedTicks = measurement.DotAll.MatchedTicks,
                    offTargetWindows = measurement.DotAll.OffTargetWindows,
                    offTargetLogTicks = measurement.DotAll.OffTargetLogTicks,
                    note = "the same world, the same ticks, but every target the replay can express is counted in: main boss, second boss (on unless SECOND_TARGET=0) and up to three add actors of each parse. This is the scope §4.4 (3) asks for. It is NOT what the dot gate reads - dot-windows-main-target keeps its own main-target denominator so its history stays comparable",
                },
                perStatus = measurement.Dot.Statuses.Select(status => new
                {
                    statusId = status.StatusId,
                    n = status.Windows,
                    emptyWindows = status.EmptyWindows,
                    passedWindows = status.Passed,
                    passed = reportOnly
                        ? (bool?)null
                        : status.Windows > 0 && Rate(status.Passed, status.Windows) >= thresholds.Dot,
                    rate = Rate(status.Passed, status.Windows),
                    logTicks = status.LogTicks,
                    worldTicks = status.WorldTicks,
                    matchedTicks = status.MatchedTicks,
                    failures = new
                    {
                        coverageShortfall = status.CoverageDeficit,
                        coverageExcess = status.CoverageExcess,
                        timing = status.Timing,
                    },
                    offTarget = new
                    {
                        windows = status.OffTargetWindows,
                        logTicks = status.OffTargetLogTicks,
                    },
                }).ToArray(),
            },
            buff = new
            {
                statusId = BuffGateStatus,
                n = gateBuff.Anchored,
                matched = gateBuff.Matched,
                rate = Rate(gateBuff.Matched, gateBuff.Anchored),
                unanchored = gateBuff.Unanchored,
                startDeltaP50Ms = gateBuff.StartDeltaP50Ms,
                startDeltaP90Ms = gateBuff.StartDeltaP90Ms,
                endDeltaP50Ms = gateBuff.EndDeltaP50Ms,
                endDeltaP90Ms = gateBuff.EndDeltaP90Ms,
                missing = gateBuff.Missing,
                durationMismatch = gateBuff.DurationMismatch,
                extra = gateBuff.Extra,
                semantic = gateBuff.Semantic,
                perStatus = measurement.BuffAnchored.Statuses.Select(status => new
                {
                    statusId = status.StatusId,
                    log = status.Log,
                    anchored = status.Anchored,
                    unanchored = status.Unanchored,
                    matched = status.Matched,
                    rate = Rate(status.Matched, status.Anchored),
                    startDeltaP50Ms = status.StartDeltaP50Ms,
                    startDeltaP90Ms = status.StartDeltaP90Ms,
                    endDeltaP50Ms = status.EndDeltaP50Ms,
                    endDeltaP90Ms = status.EndDeltaP90Ms,
                    logDurationP50Ms = status.LogDurationP50Ms,
                    worldDurationP50Ms = status.WorldDurationP50Ms,
                    missing = status.Missing,
                    durationMismatch = status.DurationMismatch,
                    extra = status.Extra,
                    semantic = status.Semantic,
                }).ToArray(),
                rawDiagnostic = new
                {
                    note = "raw applybuff alignment (diagnostic only): the log's applybuff lags the applying action's cast by ~one animation lock, so the gate uses the cast-anchored start above; the end delta is worldEnd - logEnd",
                    perStatus = measurement.Buff.Statuses.Select(status => new
                    {
                        statusId = status.StatusId,
                        log = status.Log,
                        world = status.World,
                        matched = status.Matched,
                        startDeltaP50Ms = status.StartDeltaP50Ms,
                        startDeltaP90Ms = status.StartDeltaP90Ms,
                        endDeltaP50Ms = status.EndDeltaP50Ms,
                        endDeltaP90Ms = status.EndDeltaP90Ms,
                    }).ToArray(),
                },
                diagnostics = new
                {
                    statuses = songs.Select(status => new
                    {
                        statusId = status.StatusId,
                        log = status.Log,
                        anchored = status.Anchored,
                        matched = status.Matched,
                        n = status.Anchored,
                        rate = Rate(status.Matched, status.Anchored),
                        missing = status.Missing,
                        durationMismatch = status.DurationMismatch,
                        extra = status.Extra,
                        semantic = status.Semantic,
                    }).ToArray(),
                    coverage = SongCoverage,
                },
                unmodelled = measurement.Unmodelled.Select(row => new
                {
                    statusId = row.StatusId,
                    applied = row.Applied,
                    refreshed = row.Refreshed,
                }).ToArray(),
            },
            dotExtraTicks = new
            {
                total = measurement.DotExtra.Total,
                insideWindow = measurement.DotExtra.InsideWindow,
                inUntargetable = measurement.DotExtra.InUntargetable,
                targetDead = measurement.DotExtra.TargetDead,
                afterLogRemoval = measurement.DotExtra.AfterLogRemoval,
                unclassified = measurement.DotExtra.Unclassified,
                byTarget = measurement.DotExtra.ByTarget.Select(row => new
                {
                    targetObjectId = row.TargetObjectId,
                    count = row.Count,
                }).ToArray(),
                byStatus = measurement.DotExtra.ByStatus.Select(row => new
                {
                    statusId = row.StatusId,
                    count = row.Count,
                    inUntargetable = row.InUntargetable,
                    targetDead = row.TargetDead,
                    afterLogRemoval = row.AfterLogRemoval,
                    unclassified = row.Unclassified,
                }).ToArray(),
                note = "world DoT ticks that match no log tick and fall outside every log window; the buckets are priority-ordered (dead > idle > afterRemoval) and mutually exclusive, with the remainder in unclassified, so targetDead + inUntargetable + afterLogRemoval + unclassified = total (additive); insideWindow counts the timing-only leftovers",
            },
            damage = new
            {
                threshold = DamageSpreadThreshold,
                canonical = DamageBlock(measurement.DamageCanonical),
                direct = DamageBlock(measurement.DamageDirect),
                note = "the previous brd-fidelity-v1 report reported 0.242 for lindwurm from the fitted scheduler arm (FflogsReplay.RunForce); the numbers here come from the canonical direct-world arm and the direct (no proc script) arm and are not comparable",
            },
            controls = new
            {
                identity = new
                {
                    cast = ControlBlock(measurement.Controls.IdentityCast, reportOnly),
                    dot = ControlBlock(measurement.Controls.IdentityDot, reportOnly),
                    passed = reportOnly
                        ? (bool?)null
                        : measurement.Controls.IdentityCast.Passed && measurement.Controls.IdentityDot.Passed,
                },
                shift300 = new
                {
                    cast = ControlBlock(measurement.Controls.ShiftCast, reportOnly),
                    threshold = measurement.Controls.ShiftThreshold,
                    passed = reportOnly ? (bool?)null : measurement.Controls.ShiftCast.Passed,
                },
                dotShift400 = new
                {
                    dot = ControlBlock(measurement.Controls.DotShift400, reportOnly),
                    threshold = thresholds.Dot,
                    passed = reportOnly ? (bool?)null : measurement.Controls.DotShift400.Passed,
                },
                dotShift50 = new
                {
                    dot = ControlBlock(measurement.Controls.DotShift50, reportOnly),
                    threshold = FidelityFightRunner.IdentityThreshold,
                    passed = reportOnly ? (bool?)null : measurement.Controls.DotShift50.Passed,
                },
            },
            parses = measurement.Parses.Select(parse => new
            {
                report = parse.Report,
                fight = parse.FightId,
                n = parse.CastTotal,
                cast = new
                {
                    matched = parse.Cast.Matched,
                    rate = parse.Cast.Rate,
                },
                direct = new
                {
                    matched = parse.Direct.Matched,
                    rate = parse.Direct.Rate,
                },
                // 严格认证口径：与上面的棘轮并列输出。分母含日志里所有 mapped 的 gcd/ogcd，
                // 双向遗漏都写出来，排除项单独列（不静默从分母消失）。
                strict = new
                {
                    matched = parse.Strict.Matched,
                    logTotal = parse.Strict.LogTotal,
                    worldTotal = parse.Strict.WorldTotal,
                    recall = parse.Strict.Recall,
                    precision = parse.Strict.Precision,
                    missRate = parse.Strict.MissRate,
                    unmatchedLog = parse.Strict.UnmatchedLog.Count,
                    unmatchedWorld = parse.Strict.UnmatchedWorld.Count,
                    excluded = parse.Strict.Excluded.Count,
                },
                dot = new
                {
                    n = parse.Dot.Windows,
                    emptyWindows = parse.Dot.EmptyWindows,
                    passedWindows = parse.Dot.Passed,
                    passed = reportOnly
                        ? (bool?)null
                        : parse.Dot.Windows > 0 && parse.Dot.Rate >= thresholds.Dot,
                    rate = parse.Dot.Rate,
                    logTicks = parse.Dot.LogTicks,
                    worldTicks = parse.Dot.WorldTicks,
                    offTargetWindows = parse.Dot.OffTargetWindows,
                },
                buffAnchored = BuffGateBlock(parse.BuffAnchored),
                buffRaw = new
                {
                    n = parse.Buff.LogIntervals,
                    matched = parse.Buff.Matched,
                    rate = parse.Buff.Rate,
                },
                damage = new
                {
                    measured = parse.DamageMeasured,
                    canonicalRatio = parse.CanonicalDamageRatio,
                    directRatio = parse.DirectDamageRatio,
                },
                events = new
                {
                    available = parse.EventsAvailable,
                    reason = parse.EventsReason,
                },
            }).ToArray(),
            reasons = measurement.Reasons.Select(reason => new
            {
                reason = reason.Reason,
                count = reason.Count,
            }).ToArray(),
            blockedByHarness = HarnessLimits,
            // 认证门：与上面的棘轮并列，但不并进 gate。它回答"世界复现了日志没有"，
            // 四态里 UNTESTED 与 FAIL 都让 certification.verdict 不是 pass。
            certification = CertificationBlock(FidelityCertificationBuilder.Build(measurement)),
            untested = Untested(measurement),
        };
    }

    // 单条阈值的块。重定按契约（`docs/contracts/brd-fidelity-v1.md`）：阈值 = 实测 − 2.0 个百分点、
    // 向下取到 0.1 %、夹在 [0.60, 0.99]，且永远不高于实测。`margin` 是阈值与本次实测的差，
    // 实测变好时它是负得更多，不会悄悄把阈值抬上去。`status` 由同一个判据推出来，不是常量。
    private static object MetricThreshold(
        string metric, int matched, int total, double value, double initial, bool reportOnly)
    {
        var measured = Rate(matched, total);
        var compliant = value <= measured - RecalibrationMargin + 1e-9;
        return new
        {
            value,
            initial,
            measured,
            n = total,
            passed = reportOnly ? (bool?)null : total > 0 && measured >= value,
            recalibration = new
            {
                status = RecalibrationStatus(value, initial, measured),
                compliant,
                rule = "threshold = floor(measured - 2.0 pp, 0.1 %) clamped to [0.60, 0.99]; never above measured",
                metric,
                initial,
                measured,
                threshold = value,
                margin = Math.Round(value - measured, 4),
            },
        };
    }

    /// <summary>
    /// 重定标签：`compliant = value &lt;= measured - 0.02 + 1e-9`。
    /// compliant 且 value &lt; initial → `recalibrated`；compliant 且 value &gt;= initial → `frozen-above-rule`；
    /// 不满足规则（含 value &gt; measured）→ `invalid`（value &gt; measured 时门必然为 false）。
    /// 夹在"实测 −2.0 pp"与实测之间的阈值也不算合规——它会让 2.0 pp 的余量名存实亡。
    /// </summary>
    internal static string RecalibrationStatus(double value, double initial, double measured)
    {
        var compliant = value <= measured - RecalibrationMargin + 1e-9;
        if (!compliant)
            return "invalid";
        return value < initial ? "recalibrated" : "frozen-above-rule";
    }

    private static object CastBlock(FidelityMeasurement.CastMatch match) => new
    {
        matched = match.Matched,
        n = match.Total,
        rate = match.Rate,
        gcd = new
        {
            matched = match.GcdMatched,
            n = match.GcdTotal,
            rate = Rate(match.GcdMatched, match.GcdTotal),
        },
        ogcd = new
        {
            matched = match.OgcdMatched,
            n = match.OgcdTotal,
            rate = Rate(match.OgcdMatched, match.OgcdTotal),
        },
    };

    private static object ControlBlock(FidelityControlResult result, bool reportOnly) => new
    {
        matched = result.Matched,
        n = result.Total,
        rate = result.Rate,
        passed = reportOnly ? (bool?)null : result.Passed,
    };

    // damage 暂不判门：<50 % 离散度是在旧的 scheduler 臂上定义的，
    // 现在的 canonical / direct 臂换了口径，先只报读数，阈值问题留给 owner。
    private static object DamageBlock(FidelityDamageArm arm) => new
    {
        arm = arm.Arm,
        available = arm.Available,
        n = arm.N,
        unmeasured = arm.Unmeasured,
        reason = arm.Reason,
        meanRatio = arm.MeanRatio,
        spread = arm.Spread,
        passed = (bool?)null,
        gated = false,
        note = "not gated: the plan's <50 % dispersion was defined on the old scheduler arm; this arm is context only",
    };

    // 门的 buff 分子/分母只来自 141：歌曲没有可靠日志覆盖，不能混进同一个率里。
    private static FidelityMeasurement.BuffAnchoredStatusMatch BuffGateRow(FidelityFightMeasurement measurement) =>
        StatusRow(measurement.BuffAnchored.Statuses, BuffGateStatus);

    private static FidelityMeasurement.BuffAnchoredStatusMatch[] SongRows(FidelityFightMeasurement measurement)
    {
        var rows = new List<FidelityMeasurement.BuffAnchoredStatusMatch>(SongStatuses.Count);
        for (var status = 0; status < SongStatuses.Count; status++)
            rows.Add(StatusRow(measurement.BuffAnchored.Statuses, SongStatuses[status]));
        return [.. rows];
    }

    private static object BuffGateBlock(FidelityMeasurement.BuffAnchoredMatch match)
    {
        var row = StatusRow(match.Statuses, BuffGateStatus);
        return new
        {
            n = row.Anchored,
            matched = row.Matched,
            rate = Rate(row.Matched, row.Anchored),
            missing = row.Missing,
            durationMismatch = row.DurationMismatch,
        };
    }

    // 缺这一行时返回全 0 行（门会因 n=0 失败）；`MatchAnchoredBuffIntervals` 会为每个建模状态铺行，
    // 正常情况下 141 一定在。
    private static FidelityMeasurement.BuffAnchoredStatusMatch StatusRow(
        IReadOnlyList<FidelityMeasurement.BuffAnchoredStatusMatch> rows, uint statusId)
    {
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].StatusId == statusId)
                return rows[index];
        }

        return new FidelityMeasurement.BuffAnchoredStatusMatch(
            statusId, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    }

    /// <summary>
    /// 认证块。四态直接落字符串，`measured` 在分母为 0 时是 <c>null</c>——写 0 会被读成"全错"。
    /// `verdict` 与 `certifies` 由 `FidelityCertification` 推，不在这里另立一套判据。
    /// </summary>
    private static object CertificationBlock(IReadOnlyList<FidelityCertification.Item> items)
    {
        return new
        {
            verdict = FidelityCertification.Verdict(items),
            certifies = FidelityCertification.Certifies(items),
            note = "certification is separate from the gate above: the gate is a regression ratchet (threshold = measured - 2.0 pp), this block applies the fixed 99/95/95/100 bar. UNTESTED is not a pass, and any UNTESTED or FAIL keeps verdict away from pass",
            items = items.Select(item => new
            {
                key = item.Key,
                target = item.Target,
                measured = item.Measured,
                numerator = item.Numerator,
                denominator = item.Denominator,
                status = item.Status,
                detail = item.Detail,
            }).ToArray(),
        };
    }

    private static IReadOnlyList<string> Untested(FidelityFightMeasurement measurement)
    {
        var items = new List<string>();
        foreach (var parse in measurement.Parses)
        {
            if (parse.EventsAvailable)
                continue;
            items.Add($"no log events for {parse.Report}:f{parse.FightId} ({parse.EventsReason}) - cast still measured, DoT/buff excluded");
        }

        // 认证缺口从 certification 块派生，不在这里再手写一遍：两处各写一份迟早会
        // 对不上，而这份清单的作用正是"别把 gate=pass 读成世界复现了日志"。
        // 只报 UNTESTED（真正没量出来的），NOT-APPLICABLE 有结构理由，不算缺口。
        var certification = FidelityCertificationBuilder.Build(measurement);
        if (FidelityCertification.Verdict(certification) != "pass")
        {
            items.Add("certification 99/95/95/100 is NOT met by this report: the gate above is a regression ratchet (threshold = measured - 2.0 pp), not a fidelity certificate");
        }

        foreach (var item in certification)
        {
            if (item.Status != FidelityCertification.Status.Untested)
                continue;
            items.Add($"certification item '{item.Key}' is UNTESTED: {item.Detail}");
        }

        return items;
    }

    private static object BuildSummary(
        IReadOnlyList<FidelitySummaryRow> rows,
        FidelityThresholds thresholdsFile,
        string thresholdsSource,
        string thresholdsHash,
        string generatedOn,
        bool reportOnly,
        string gate)
    {
        return new
        {
            schema = SummarySchema,
            generatedOn,
            mode = Mode,
            reportOnly,
            gate,
            passed = reportOnly ? (bool?)null : gate == "pass",
            thresholds = new
            {
                schema = FidelityThresholds.SchemaName,
                version = thresholdsFile.Version,
                generatedOn = thresholdsFile.GeneratedOn,
                source = thresholdsSource,
                hash = thresholdsHash,
            },
            fights = rows.Select(row => new
            {
                fight = row.Fight,
                set = row.Set,
                parses = row.Measurement.ParseCount,
                cast = new
                {
                    matched = row.Measurement.Cast.Matched,
                    n = row.Measurement.Cast.Total,
                    rate = row.Measurement.Cast.Rate,
                    threshold = row.Thresholds.Cast,
                    passed = reportOnly
                        ? (bool?)null
                        : Passes(row.Measurement.Cast.Matched, row.Measurement.Cast.Total, row.Thresholds.Cast),
                },
                // 严格认证口径：认证看这一个，棘轮看上面那一个。两者分母不同，不许互相替代。
                strict = new
                {
                    matched = row.Measurement.Strict.Matched,
                    logTotal = row.Measurement.Strict.LogTotal,
                    worldTotal = row.Measurement.Strict.WorldTotal,
                    recall = row.Measurement.Strict.Recall,
                    precision = row.Measurement.Strict.Precision,
                    missRate = row.Measurement.Strict.MissRate,
                    gcd = new
                    {
                        matched = row.Measurement.Strict.GcdMatched,
                        logTotal = row.Measurement.Strict.GcdLogTotal,
                        worldTotal = row.Measurement.Strict.GcdWorldTotal,
                    },
                    ogcd = new
                    {
                        matched = row.Measurement.Strict.OgcdMatched,
                        logTotal = row.Measurement.Strict.OgcdLogTotal,
                        worldTotal = row.Measurement.Strict.OgcdWorldTotal,
                    },
                },
                dot = new
                {
                    n = row.Measurement.Dot.Windows,
                    emptyWindows = row.Measurement.Dot.EmptyWindows,
                    passedWindows = row.Measurement.Dot.Passed,
                    passed = reportOnly
                        ? (bool?)null
                        : Passes(row.Measurement.Dot.Passed, row.Measurement.Dot.Windows, row.Thresholds.Dot),
                    rate = row.Measurement.Dot.Rate,
                    threshold = row.Thresholds.Dot,
                    coverage = new
                    {
                        onTargetWindows = row.Measurement.Dot.Windows,
                        totalWindows = row.Measurement.Dot.Windows + row.Measurement.Dot.OffTargetWindows,
                        offTargetWindows = row.Measurement.Dot.OffTargetWindows,
                        onTargetTicks = row.Measurement.Dot.LogTicks,
                        offTargetTicks = row.Measurement.Dot.OffTargetLogTicks,
                        excludedShare = row.Measurement.Dot.Windows + row.Measurement.Dot.OffTargetWindows <= 0
                            ? 0d
                            : (double)row.Measurement.Dot.OffTargetWindows
                              / (row.Measurement.Dot.Windows + row.Measurement.Dot.OffTargetWindows),
                    },
                    globalRecall = Rate(row.Measurement.Dot.GlobalMatchedTicks, row.Measurement.Dot.LogTicks),
                    logTicks = row.Measurement.Dot.LogTicks,
                    worldTicks = row.Measurement.Dot.WorldTicks,
                    offTargetWindows = row.Measurement.Dot.OffTargetWindows,
                },
                buff = BuffSummaryBlock(row, reportOnly),
                songs = SongsSummaryBlock(row.Measurement),
                damage = new
                {
                    available = row.Measurement.DamageCanonical.Available,
                    n = row.Measurement.DamageCanonical.N,
                    unmeasured = row.Measurement.DamageCanonical.Unmeasured,
                    canonicalSpread = row.Measurement.DamageCanonical.Spread,
                    directSpread = row.Measurement.DamageDirect.Spread,
                },
                controls = new
                {
                    identityCast = row.Measurement.Controls.IdentityCast.Rate,
                    identityDot = row.Measurement.Controls.IdentityDot.Rate,
                    shiftCast = row.Measurement.Controls.ShiftCast.Rate,
                    dotShift400 = row.Measurement.Controls.DotShift400.Rate,
                    dotShift50 = row.Measurement.Controls.DotShift50.Rate,
                    identityPassed = reportOnly
                        ? (bool?)null
                        : row.Measurement.Controls.IdentityCast.Passed && row.Measurement.Controls.IdentityDot.Passed,
                    shiftPassed = reportOnly ? (bool?)null : row.Measurement.Controls.ShiftCast.Passed,
                    dotShift400Passed = reportOnly ? (bool?)null : row.Measurement.Controls.DotShift400.Passed,
                    dotShift50Passed = reportOnly ? (bool?)null : row.Measurement.Controls.DotShift50.Passed,
                },
                passed = reportOnly ? (bool?)null : row.Gate == "pass",
                gate = row.Gate,
                // 认证门：逐副本四态。它不改上面的 gate，也不被 gate 影响。
                certification = CertificationBlock(FidelityCertificationBuilder.Build(row.Measurement)),
                report = row.Report,
            }).ToArray(),
        };
    }

    private static object BuffSummaryBlock(FidelitySummaryRow row, bool reportOnly)
    {
        var buff = BuffGateRow(row.Measurement);
        return new
        {
            statusId = BuffGateStatus,
            matched = buff.Matched,
            n = buff.Anchored,
            rate = Rate(buff.Matched, buff.Anchored),
            threshold = row.Thresholds.Buff,
            passed = reportOnly ? (bool?)null : Passes(buff.Matched, buff.Anchored, row.Thresholds.Buff),
        };
    }

    private static object SongsSummaryBlock(FidelityFightMeasurement measurement)
    {
        var songs = SongRows(measurement);
        var anchored = 0;
        var matched = 0;
        for (var index = 0; index < songs.Length; index++)
        {
            anchored += songs[index].Anchored;
            matched += songs[index].Matched;
        }

        return new
        {
            matched,
            n = anchored,
            rate = Rate(matched, anchored),
            note = "diagnostics only; no log coverage for song applybuff",
        };
    }

    private static void PrintFight(FidelityFightMeasurement measurement, FidelityFightThresholds thresholds, bool reportOnly)
    {
        var cast = measurement.Cast;
        var dot = measurement.Dot;
        var gateBuff = BuffGateRow(measurement);
        var songs = SongRows(measurement);
        Console.WriteLine();
        Console.WriteLine($"fidelity {measurement.Fight} (set {measurement.Set}, {measurement.ParseCount} parses)");
        Console.WriteLine("  metric   matched/n            rate    threshold  verdict");
        PrintRow("cast", cast.Matched, cast.Total, thresholds.Cast, reportOnly);
        PrintRow("dot", dot.Passed, dot.Windows, thresholds.Dot, reportOnly);
        PrintRow("buff141", gateBuff.Matched, gateBuff.Anchored, thresholds.Buff, reportOnly);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  split    gcd {cast.GcdMatched}/{cast.GcdTotal} ({Percent(Rate(cast.GcdMatched, cast.GcdTotal))}), "
            + $"ogcd {cast.OgcdMatched}/{cast.OgcdTotal} ({Percent(Rate(cast.OgcdMatched, cast.OgcdTotal))}), "
            + $"direct arm {measurement.Direct.Matched}/{measurement.Direct.Total} ({Percent(measurement.Direct.Rate)}), "
            + $"skipped {measurement.CastSkipped}/{cast.Total}"));
        var totalDotWindows = dot.Windows + dot.OffTargetWindows;
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  dot      coverage on-target {dot.Windows}/{totalDotWindows} window(s) "
            + $"({Percent(totalDotWindows <= 0 ? 0 : (double)dot.Windows / totalDotWindows)}), "
            + $"ticks {dot.LogTicks} on-target / {dot.OffTargetLogTicks} off-target "
            + $"({Percent(totalDotWindows <= 0 ? 0 : (double)dot.OffTargetWindows / totalDotWindows)} excluded); "
            + $"empty windows={dot.EmptyWindows}"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  dot      global recall {dot.GlobalMatchedTicks}/{dot.LogTicks} ({Percent(Rate(dot.GlobalMatchedTicks, dot.LogTicks))}), "
            + $"world/log ticks {dot.WorldTicks}/{dot.LogTicks} ({Percent(dot.LogTicks == 0 ? 0 : (double)dot.WorldTicks / dot.LogTicks)})"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  dot      failures coverage-shortfall={dot.CoverageDeficit} coverage-excess={dot.CoverageExcess} "
            + $"timing={dot.Timing}; off-target windows={dot.OffTargetWindows} ticks={dot.OffTargetLogTicks} "
            + $"(other boss={dot.OffTargetBossWindows}/{dot.OffTargetBossLogTicks}, adds={dot.OffTargetOtherWindows}/{dot.OffTargetOtherLogTicks}, excluded); "
            + $"excess ticks in untargetable={dot.ExcessTicksInUntargetable}"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  dot      applies log={measurement.DotApplies.Log} world={measurement.DotApplies.World} "
            + $"rejected casts={measurement.DotApplies.RejectedCasts}"));
        foreach (var bucket in dot.TickCountDelta)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  dot      world-log ticks {bucket.Delta,3}: {bucket.Count} window(s)"));
        }

        foreach (var status in dot.Statuses)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  dot {status.StatusId,-5} {status.Passed}/{status.Windows} ({Percent(Rate(status.Passed, status.Windows))}) "
                + $"ticks {status.WorldTicks}/{status.LogTicks} empty={status.EmptyWindows} shortfall={status.CoverageDeficit} "
                + $"excess={status.CoverageExcess} timing={status.Timing} offTarget={status.OffTargetWindows}"));
        }

        foreach (var status in measurement.BuffAnchored.Statuses)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  buff {status.StatusId,-5} {status.Matched}/{status.Anchored} ({Percent(Rate(status.Matched, status.Anchored))}) "
                + $"anchored={status.Anchored}/{status.Log} unanchored={status.Unanchored} world={status.Extra + status.Matched} "
                + $"dStartP50={status.StartDeltaP50Ms:F0} P90={status.StartDeltaP90Ms:F0} "
                + $"dEndP50={status.EndDeltaP50Ms:F0} P90={status.EndDeltaP90Ms:F0} "
                + $"logDurP50={status.LogDurationP50Ms:F0} worldDurP50={status.WorldDurationP50Ms:F0} "
                + $"missing={status.Missing} durMismatch={status.DurationMismatch} extra={status.Extra} semantic={status.Semantic}"));
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  songs    {string.Join(", ", songs.Select(s => $"{s.StatusId} {s.Matched}/{s.Anchored} ({Percent(Rate(s.Matched, s.Anchored))})"))} (diagnostics only)"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  buff     raw applybuff start P50={string.Join('|', measurement.Buff.Statuses.Select(s => $"{s.StatusId}:{s.StartDeltaP50Ms:F0}"))} "
            + $"end P50={string.Join('|', measurement.Buff.Statuses.Select(s => $"{s.StatusId}:{s.EndDeltaP50Ms:F0}"))}"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  dotExtra total={measurement.DotExtra.Total} insideWindow={measurement.DotExtra.InsideWindow} "
            + $"untargetable={measurement.DotExtra.InUntargetable} targetDead={measurement.DotExtra.TargetDead} "
            + $"afterLogRemoval={measurement.DotExtra.AfterLogRemoval} unclassified={measurement.DotExtra.Unclassified}"));

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  controls identity cast={Percent(measurement.Controls.IdentityCast.Rate)} "
            + $"dot={Percent(measurement.Controls.IdentityDot.Rate)} "
            + $"({(measurement.Controls.IdentityCast.Passed && measurement.Controls.IdentityDot.Passed ? "PASS" : "FAIL")}); "
            + $"shift300 cast={Percent(measurement.Controls.ShiftCast.Rate)} "
            + $"(threshold {Percent(measurement.Controls.ShiftThreshold)}, "
            + $"{(measurement.Controls.ShiftCast.Passed ? "PASS" : "FAIL")})"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  controls dotShift400={Percent(measurement.Controls.DotShift400.Rate)} "
            + $"(threshold {Percent(thresholds.Dot)}, {(measurement.Controls.DotShift400.Passed ? "PASS" : "FAIL")}); "
            + $"dotShift50={Percent(measurement.Controls.DotShift50.Rate)} "
            + $"(threshold {Percent(FidelityFightRunner.IdentityThreshold)}, "
            + $"{(measurement.Controls.DotShift50.Passed ? "PASS" : "FAIL")})"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  recal    cast={RecalibrationStatus(thresholds.Cast, InitialCastThreshold, Rate(cast.Matched, cast.Total))} "
            + $"dot={RecalibrationStatus(thresholds.Dot, InitialDotThreshold, Rate(dot.Passed, dot.Windows))} "
            + $"buff={RecalibrationStatus(thresholds.Buff, InitialBuffThreshold, Rate(gateBuff.Matched, gateBuff.Anchored))}"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  damage   canonical n={measurement.DamageCanonical.N} "
            + $"unmeasured={measurement.DamageCanonical.Unmeasured} "
            + $"mean={measurement.DamageCanonical.MeanRatio:F5} spread={measurement.DamageCanonical.Spread:F3}; "
            + $"direct n={measurement.DamageDirect.N} spread={measurement.DamageDirect.Spread:F3}"));
        foreach (var row in measurement.Reasons.Take(5))
            Console.WriteLine($"  reason   {row.Count,5} x {row.Reason}");
        Console.WriteLine($"  gate     {Gate(measurement, thresholds, reportOnly)}");
    }

    private static void PrintRow(string metric, int matched, int total, double threshold, bool reportOnly)
    {
        var rate = Rate(matched, total);
        var verdict = reportOnly ? "n/a" : total > 0 && rate >= threshold ? "PASS" : "FAIL";
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  {metric,-8} {matched,6}/{total,-6} {Percent(rate),8} {Percent(threshold),9}    {verdict}"));
    }

    private static void PrintSummaryTable(
        IReadOnlyList<FidelitySummaryRow> rows,
        FidelityThresholds thresholdsFile,
        bool reportOnly)
    {
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"B6 fidelity summary (thresholds {thresholdsFile.Version}, generatedOn {thresholdsFile.GeneratedOn}, "
            + $"recalibration {RecalibrationLabel(rows)})"));
        Console.WriteLine("  fight      set            parses  cast    dot     cov-off buff141 songs   gate");
        foreach (var row in rows)
        {
            var cast = Rate(row.Measurement.Cast.Matched, row.Measurement.Cast.Total);
            var dot = row.Measurement.Dot.Rate;
            var gateBuff = BuffGateRow(row.Measurement);
            var songs = SongRows(row.Measurement);
            var anchored = 0;
            var matched = 0;
            for (var index = 0; index < songs.Length; index++)
            {
                anchored += songs[index].Anchored;
                matched += songs[index].Matched;
            }

            var totalDotWindows = row.Measurement.Dot.Windows + row.Measurement.Dot.OffTargetWindows;
            var excluded = totalDotWindows <= 0 ? 0d : (double)row.Measurement.Dot.OffTargetWindows / totalDotWindows;
            var verdict = reportOnly ? "off" : row.Gate;
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {row.Fight,-10} {row.Set,-14} {row.Measurement.ParseCount,6}  {Percent(cast),6}  {Percent(dot),6}  "
                + $"{Percent(excluded),7}  {Percent(Rate(gateBuff.Matched, gateBuff.Anchored)),6}  "
                + $"{Percent(Rate(matched, anchored)),6}  {verdict}"));
        }
    }

    // 汇总标题的标签也由同一个 `RecalibrationStatus` 推出来：有任何一条不合规就写 invalid。
    private static string RecalibrationLabel(IReadOnlyList<FidelitySummaryRow> rows)
    {
        var statuses = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var gateBuff = BuffGateRow(row.Measurement);
            statuses.Add(RecalibrationStatus(row.Thresholds.Cast, InitialCastThreshold,
                Rate(row.Measurement.Cast.Matched, row.Measurement.Cast.Total)));
            statuses.Add(RecalibrationStatus(row.Thresholds.Dot, InitialDotThreshold,
                Rate(row.Measurement.Dot.Passed, row.Measurement.Dot.Windows)));
            statuses.Add(RecalibrationStatus(row.Thresholds.Buff, InitialBuffThreshold,
                Rate(gateBuff.Matched, gateBuff.Anchored)));
        }

        return string.Join('|', statuses);
    }

    private static string Percent(double value) =>
        (value * 100d).ToString("F1", CultureInfo.InvariantCulture) + "%";

    private static double Rate(int matched, int total) => FidelityMeasurement.Rate(matched, total);

    private static string RequireGeneratedOn(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException(
                "--generated-on=YYYY-MM-DD is required by fidelity (it is never read from the clock).");
        }

        var generatedOn = value.Trim();
        if (!DateTime.TryParseExact(
                generatedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            throw new ArgumentException($"--generated-on '{generatedOn}' must be written as YYYY-MM-DD.");
        }

        return generatedOn;
    }

    // 相对路径按仓库根解析；测试可注入临时根。默认路径（config/...）也走这一条。
    private static string ResolveUnder(string root, string? path, string fallback)
    {
        var chosen = string.IsNullOrWhiteSpace(path) ? fallback : path;
        return Path.IsPathRooted(chosen) ? Path.GetFullPath(chosen) : Path.GetFullPath(Path.Combine(root, chosen));
    }

    private static void WriteJson(string path, object value)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, JsonSerializer.Serialize(value, JsonOptions));
    }

    /// <summary>行级对账表的落盘格式：JSONL，第一行是表头（计数与守恒自检），其后一行一条事件。</summary>
    private static readonly JsonSerializerOptions LedgerJsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>
    /// 写 cast 行级对账表。
    ///
    /// <para>
    /// 表头写的是守恒自检而不是再抄一遍报告里的率：`matched + unmatchedLog = logTotal`、
    /// `matched + unmatchedWorld = worldTotal`，两条都由行数现算，并额外与
    /// <see cref="FidelityStrictMatcher.StrictMatch"/> 上的同一组计数比对。两边不一致时抛异常——
    /// 一张漏行的对账表比没有对账表更糟，因为它看起来像完整证据。
    /// </para>
    /// </summary>
    private static void WriteCastLedger(string path, FidelityFightMeasurement measurement)
    {
        var rows = measurement.CastLedger;
        var matched = 0;
        var unmatchedLog = 0;
        var unmatchedWorld = 0;
        var excluded = 0;
        foreach (var row in rows)
        {
            switch (row.Outcome)
            {
                case FidelityCastLedgerOutcome.Matched:
                    matched++;
                    break;
                case FidelityCastLedgerOutcome.UnmatchedLog:
                    unmatchedLog++;
                    break;
                case FidelityCastLedgerOutcome.UnmatchedWorld:
                    unmatchedWorld++;
                    break;
                case FidelityCastLedgerOutcome.Excluded:
                    excluded++;
                    break;
                default:
                    throw new InvalidDataException(
                        $"cast ledger: unknown outcome '{row.Outcome}' on {row.Report}/{row.FightId}.");
            }
        }

        var strict = measurement.Strict;
        var problems = new List<string>();
        if (matched + unmatchedLog != strict.LogTotal)
        {
            problems.Add($"matched({matched}) + unmatchedLog({unmatchedLog}) != strict.LogTotal({strict.LogTotal})");
        }

        if (matched + unmatchedWorld != strict.WorldTotal)
        {
            problems.Add(
                $"matched({matched}) + unmatchedWorld({unmatchedWorld}) != strict.WorldTotal({strict.WorldTotal})");
        }

        if (excluded != strict.Excluded.Count)
        {
            problems.Add($"excluded({excluded}) != strict.Excluded.Count({strict.Excluded.Count})");
        }

        if (problems.Count > 0)
        {
            throw new InvalidDataException(
                $"cast ledger for '{measurement.Fight}' does not balance: {string.Join("; ", problems)}.");
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(JsonSerializer.Serialize(
            new
            {
                kind = "header",
                schema = FidelityCastLedger.Schema,
                fight = measurement.Fight,
                set = measurement.Set,
                parses = measurement.ParseCount,
                counts = new
                {
                    matched,
                    unmatchedLog,
                    unmatchedWorld,
                    excluded,
                    logTotal = strict.LogTotal,
                    worldTotal = strict.WorldTotal,
                },
                conservation = new
                {
                    logBalances = matched + unmatchedLog == strict.LogTotal,
                    worldBalances = matched + unmatchedWorld == strict.WorldTotal,
                    excludedBalances = excluded == strict.Excluded.Count,
                },
            },
            LedgerJsonOptions));
        writer.Write('\n');
        foreach (var row in rows)
        {
            writer.Write(JsonSerializer.Serialize(row with { Kind = "row" }, LedgerJsonOptions));
            writer.Write('\n');
        }
    }

    private sealed record FidelitySummaryRow(
        string Set,
        string Fight,
        FidelityFightMeasurement Measurement,
        FidelityFightThresholds Thresholds,
        string Gate,
        string Report);
}
