using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// E1（`docs/plans/2026-10-23-window-order-and-dot-timing.md` §5）：**DoT 时点值多少钱**。
///
/// 两段读数，共用同一批基线 episode（每条参考 parse 跑一次、时长取那条 parse 自己的）：
///
/// * **E1.0（纯读数）**：DoT 提交（stormbite / caustic-bite / iron-jaws，GCD）相对**各自一侧**的
///   猛者窗起点的偏移，按 2 秒分桶（−8..+22 秒），外加每窗 DoT 提交数与动作分解；
///   两侧总数的比值显式写出分母（解析侧记录）。
/// * **E1.1（反事实）**：对每条 parse 的**我们自己的**前 N 个窗，只做一次 DoT 时点改动，跑臂 B：
///   - `move-force`：把窗前最后一次 DoT（`[start−6s, start)`）挪到窗内**最后一个 GCD 槽**，
///     ban 覆盖 `[t_pre, lastAtMs)`（现有臂，保留作对照）；
///   - `move-natural`：只 ban `[t_pre, start)`（禁到窗起点、**不强制**），让策略自己在窗内刷；
///   - `clip`：不 ban，只在基线该窗**最后一个 Filler 意图的 GCD** 槽上强制这一发（提前重刷）。
///   有效窗按各臂语义单独判；不满足就如实记 invalid，**不当 0**。
///
/// 判定写死（§5.3）：有效窗上按 parse 求和 `Σ_窗 Δ / obj_A`，取中位；方向一致率 =
/// `Δ > 0` 的有效窗 / 有效窗数。中位 ≥ 0.5 % 且一致率 ≥ 70 % ⇒ `lever`；有效窗 0 ⇒ `no-object`；
/// 其余 ⇒ `not-lever`。**三臂各自报，不合并成一个结论，也不改门限**。
///
/// 这个文件只加读数与实验驱动：不改策略、权重、世界机制。`WatchWindows` 是只读观测面，
/// 臂 A 的带窗跑与基线必须逐位相同（`RequireSameRun` 会发现"观测改了行为"）。
/// </summary>
internal static class DotTimingExperiment
{
    /// <summary>E1.1 的三个预注册臂。`move-force` 是旧臂（ban + 强制末槽），另两个是干净臂。</summary>
    internal enum DotArm
    {
        /// <summary>ban `[t_pre, lastAtMs)` + 强制窗内最后一个 GCD 槽（旧臂，作对照）。</summary>
        MoveForce,
        /// <summary>只 ban `[t_pre, start)`，不强制，让策略自己决定窗内何时刷。</summary>
        MoveNatural,
        /// <summary>不 ban；在基线该窗最后一个 Filler 意图的 GCD 槽上强制这一发（提前重刷 = clip）。</summary>
        Clip,
    }

    /// <summary>默认三臂（`--arms` 不给时）。</summary>
    internal static IReadOnlyList<DotArm> DefaultArms => [DotArm.MoveForce, DotArm.MoveNatural, DotArm.Clip];

    /// <summary>臂的稳定短名（JSON key / 命令行取值）。</summary>
    internal static string ArmName(DotArm arm) => arm switch
    {
        DotArm.MoveForce => "move-force",
        DotArm.MoveNatural => "move-natural",
        DotArm.Clip => "clip",
        _ => throw new ArgumentOutOfRangeException(nameof(arm), arm, "Unknown DotArm."),
    };

    /// <summary>臂的人读说明（JSON / 控制台共用）。</summary>
    internal static string ArmDescription(DotArm arm) => arm switch
    {
        DotArm.MoveForce =>
            "ban [tPre, lastAtMs) + force the window's last GCD slot to the pre-window DoT (old arm)",
        DotArm.MoveNatural =>
            "ban [tPre, start) only, no forced plan: the policy must refresh inside the window itself",
        DotArm.Clip =>
            "no ban; force the pre-window DoT into the window's last Filler-intent GCD slot (early refresh)",
        _ => throw new ArgumentOutOfRangeException(nameof(arm), arm, "Unknown DotArm."),
    };

    /// <summary>猛者窗长度（与 `BardEpisodeRunner.BurstWindowMs`、`IntentMatch` 同口径）。</summary>
    internal const int WindowMs = 20_000;

    /// <summary>窗前回看：找"最后一次可移动的 DoT 刷新"的区间长度（§5.2）。</summary>
    internal const int LookbackMs = 6_000;

    /// <summary>E1.0 的偏移分桶宽度；`move-natural` 的自然刷新偏移分布也用它。</summary>
    internal const int BucketWidthMs = 2_000;

    /// <summary>E1.0 分桶区间的下界（含）。</summary>
    internal const int HistogramFromMs = -8_000;

    /// <summary>E1.0 分桶区间的上界（不含）。</summary>
    internal const int HistogramToMs = 22_000;

    /// <summary>E1.0 分桶数：15 个 2 秒桶盖住 [−8, +22) 秒。</summary>
    internal const int BucketCount = (HistogramToMs - HistogramFromMs) / BucketWidthMs;

    /// <summary>判定门限：Σ_窗 Δ / obj_A 的中位下界（0.5 %，§5.3）。</summary>
    internal const double LeverMedian = 0.005;

    /// <summary>判定门限：方向一致率下界（70 %，§5.3）。</summary>
    internal const double LeverPositiveShare = 0.70;

    /// <summary>`BardIntentClass` 的 Maintain 三条；动作 id 从包内技能表推，不另抄一份。</summary>
    private static readonly BardAction[] MaintainActions =
        [BardAction.Stormbite, BardAction.CausticBite, BardAction.IronJaws];

    private static readonly uint RagingStrikesId = BardActions.Of(BardAction.RagingStrikes).CanonicalId;

    private const string VerdictMetric = "median(sum_window_delta / obj_A)";

    private const string Gate =
        "lever iff median(sum_window_delta / obj_A) >= 0.5% and positiveShare >= 70%; "
        + "0 valid windows => no-object";

    /// <summary>
    /// 跑 E1.0 + E1.1 并写 `<outputDirectory>/e1-<axis>.json`。**不覆盖已有文件**：
    /// 同名文件存在时当场抛（静默覆盖会毁掉上一轮的可比读数）。
    /// </summary>
    /// <param name="axis">boss 轴 id（`--axis`）。</param>
    /// <param name="weightsPath">报告里记的权重来源（null = 包内权重）。</param>
    /// <param name="parses">参考 parse（20 条，按 rank 升序）。</param>
    /// <param name="weights">这一轮使用的权重。</param>
    /// <param name="schedule">这一轮的时间轴。</param>
    /// <param name="windowsPerParse">每条 parse 取前几个我们自己的窗做反事实（`--windows`）。</param>
    /// <param name="arms">这一轮要跑的臂（`--arms`；顺序即报告顺序）。</param>
    /// <param name="outputDirectory">JSON 的落点目录（`--out`）。</param>
    internal static void Run(
        string axis,
        string? weightsPath,
        IReadOnlyList<FflogsReferenceSequence> parses,
        float[] weights,
        FightSchedule schedule,
        int windowsPerParse,
        IReadOnlyList<DotArm> arms,
        string outputDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axis);
        ArgumentNullException.ThrowIfNull(parses);
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentNullException.ThrowIfNull(arms);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        if (windowsPerParse < 1)
            throw new ArgumentException("--windows must be at least 1.", nameof(windowsPerParse));
        if (arms.Count == 0)
            throw new ArgumentException("--arms needs at least one arm.", nameof(arms));

        var outputPath = Path.Combine(outputDirectory, $"e1-{axis}.json");
        if (File.Exists(outputPath))
        {
            throw new ArgumentException(
                $"'{outputPath}' already exists; dot-timing never overwrites a report. "
                + "Pass a different --out or remove the old file first.");
        }

        var reports = new List<ArmReport>(arms.Count);
        foreach (var arm in arms)
            reports.Add(new ArmReport(arm));

        Console.WriteLine(
            $"dot-timing axis={axis} parses={parses.Count} windows={windowsPerParse} "
            + $"arms={string.Join(",", arms.Select(ArmName))} weights={weightsPath ?? "(embedded)"}");

        var ours = new SideReading();
        var parseSide = new SideReading();

        for (var parseIndex = 0; parseIndex < parses.Count; parseIndex++)
        {
            var parse = parses[parseIndex];
            var durationMs = checked((int)parse.DurationMs);
            var scenario = EpisodeScenario.Free with { DurationMs = durationMs };
            var episode = new EpisodeOptions(DurationMs: durationMs, Schedule: schedule, OpenerPlanKey: null);

            // 基线（臂 A 的行为面）：opener=none + 这条 parse 自己的时长。
            var baseline = RunBaseline(weights, episode, scenario);
            var ownStarts = OwnWindowStarts(baseline.Trace);
            var ourReading = SideReading.Read(ownStarts, TraceDots(baseline.Trace));
            ours.Merge(ourReading);
            parseSide.Merge(SideReading.Read(ParseWindowStarts(parse), ParseDots(parse)));

            var selected = new long[Math.Min(windowsPerParse, ownStarts.Count)];
            for (var index = 0; index < selected.Length; index++)
                selected[index] = ownStarts[index];

            var objectiveA = baseline.ObjectiveValue;
            EpisodeResult? armA = null;
            if (selected.Length > 0)
            {
                // 臂 A 的**窗内期望伤害**分母：同一场基线 + 只读观察窗。它与 baseline 必须逐位相同，
                // 否则读数无效（不是容差——观测面不许改行为）。
                var watch = new (long StartMs, long EndMs)[selected.Length];
                for (var index = 0; index < selected.Length; index++)
                    watch[index] = (selected[index], selected[index] + WindowMs);
                armA = RunBaseline(weights, episode with { WatchWindows = watch }, scenario);
                RequireSameRun(parse.Rank, baseline, armA, watch.Length);
                objectiveA = armA.ObjectiveValue;
            }

            var validityByArm = new List<string>(reports.Count);
            foreach (var report in reports)
            {
                var validInParse = 0;
                var deltaInParse = 0d;
                if (armA is not null)
                {
                    for (var index = 0; index < selected.Length; index++)
                    {
                        var startMs = selected[index];
                        var (windowGcds, lastAtMs) = GcdsInWindow(baseline.Trace, startMs);
                        var planned = BuildWindowPlan(baseline.Trace, startMs, report.Arm, out var skipReason);
                        if (planned is null)
                        {
                            var skip = skipReason ?? "unknown";
                            report.Skipped[skip] = report.Skipped.GetValueOrDefault(skip) + 1;
                            report.Windows.Add(WindowRow.CreateSkipped(
                                report.Arm, parseIndex + 1, parse.Rank, index, startMs, windowGcds,
                                windowGcds == 0 ? null : lastAtMs, skip));
                            continue;
                        }

                        var plannedWindow = planned.Value;
                        var (armB, host) = RunArmB(weights, episode, scenario, plannedWindow);
                        var delta = armB.ObjectiveValue - armA.ObjectiveValue;
                        var windowExpected = index < armA.WindowExpectedDamage.Count
                            ? armA.WindowExpectedDamage[index]
                            : 0d;
                        var (valid, reason) = EvaluateArm(report.Arm, armB, host, plannedWindow);
                        var natural = report.Arm == DotArm.MoveNatural
                            ? MaintainsInWindow(armB.Trace, startMs)
                            : NaturalReading.None;
                        report.Windows.Add(report.Arm == DotArm.MoveNatural
                            ? WindowRow.CreateNatural(
                                parseIndex + 1, parse.Rank, index, startMs, plannedWindow, armA, armB, host,
                                delta, windowExpected, valid, reason, natural)
                            : WindowRow.CreateForced(
                                report.Arm, parseIndex + 1, parse.Rank, index, startMs, plannedWindow, armA, armB,
                                host, delta, windowExpected, valid, reason));
                        if (!valid)
                        {
                            var invalidReason = reason ?? "invalid";
                            report.Invalid[invalidReason] = report.Invalid.GetValueOrDefault(invalidReason) + 1;
                            continue;
                        }

                        validInParse++;
                        deltaInParse += delta;
                        report.Deltas.Add(new WindowDelta(parseIndex, delta, armA.ObjectiveValue));
                    }
                }

                report.PerParse.Add(new Dictionary<string, object?>
                {
                    ["parse"] = parseIndex + 1,
                    ["rank"] = parse.Rank,
                    ["durationMs"] = durationMs,
                    ["selectedWindows"] = selected.Length,
                    ["validWindows"] = validInParse,
                    ["objectiveA"] = Round(objectiveA, 2),
                    ["sumDelta"] = validInParse > 0 ? Round(deltaInParse, 2) : null,
                    ["sumDeltaOfObjective"] = validInParse > 0 ? Round(deltaInParse / objectiveA, 6) : null,
                });
                validityByArm.Add($"{ArmName(report.Arm)}={validInParse}");
            }

            Console.WriteLine(
                $"  parse rank={parse.Rank} duration={durationMs}ms ownWindows={ownStarts.Count} "
                + $"ourDotSubmissions={ourReading.Total} selected={selected.Length} "
                + $"valid[{string.Join(",", validityByArm)}]");
        }

        var payload = BuildJson(axis, weightsPath, parses, schedule, windowsPerParse, reports, ours, parseSide);
        WriteJson(outputPath, payload);
        PrintReport(ours, parseSide, reports);
        Console.WriteLine($"-> {outputPath}");
    }

    // ---------------------------------------------------------------- 实验的纯逻辑面（测试直接用）

    /// <summary>
    /// 一条 parse 的一个待反事实窗（按臂构造不同的钩子）。`slots` 长度 = 基线在
    /// `[start, start+20s)` 的 GCD 提交数，只有目标槽非 null。返回 null 时
    /// <paramref name="skipReason"/> 给出原因：`empty-window` / `no-movable-refresh` /
    /// `no-filler-slot`（只有 `clip` 会产生）。三种都不是"Δ=0"，报告必须分开记。
    /// </summary>
    internal static PlannedWindow? BuildWindowPlan(
        IReadOnlyList<EpisodeTrace> trace, long startMs, DotArm arm, out string? skipReason)
    {
        ArgumentNullException.ThrowIfNull(trace);
        var (gcdCount, lastAtMs) = GcdsInWindow(trace, startMs);
        if (gcdCount == 0)
        {
            skipReason = "empty-window";
            return null;
        }

        var lookbackStart = startMs - LookbackMs;
        var tPreMs = -1L;
        var dotAction = default(BardAction);
        foreach (var entry in trace)
        {
            if (!entry.IsGcd || entry.AtMs < lookbackStart || entry.AtMs >= startMs)
                continue;
            if (!TryMaintain(entry.ActionId, out var action))
                continue;
            if (entry.AtMs <= tPreMs)
                continue;
            tPreMs = entry.AtMs;
            dotAction = action;
        }

        if (tPreMs < 0)
        {
            skipReason = "no-movable-refresh";
            return null;
        }

        switch (arm)
        {
            case DotArm.MoveForce:
            {
                var slots = new BardAction?[gcdCount];
                slots[^1] = dotAction;
                skipReason = null;
                // ban 到基线最后一个窗内 GCD：把窗外那次刷新也禁掉，只有 forced 末槽能刷。
                return new PlannedWindow(
                    arm, startMs, gcdCount, lastAtMs, tPreMs, dotAction,
                    new ForcedGcdPlan(startMs, startMs + WindowMs, slots),
                    new BannedGcdWindow(MaintainActions, tPreMs, lastAtMs), -1);
            }

            case DotArm.MoveNatural:
            {
                skipReason = null;
                // 只禁到窗起点（不含 start）：窗内刷新交给策略自己，不强制任何槽。
                return new PlannedWindow(
                    arm, startMs, gcdCount, lastAtMs, tPreMs, dotAction,
                    null, new BannedGcdWindow(MaintainActions, tPreMs, startMs), -1);
            }

            case DotArm.Clip:
            {
                var fillerSlot = LastFillerSlot(trace, startMs);
                if (fillerSlot < 0)
                {
                    skipReason = "no-filler-slot";
                    return null;
                }

                var slots = new BardAction?[gcdCount];
                slots[fillerSlot] = dotAction;
                skipReason = null;
                // 不 ban：窗外那次刷新保留，窗内再多刷一次（提前重刷 = clip）。
                return new PlannedWindow(
                    arm, startMs, gcdCount, lastAtMs, tPreMs, dotAction,
                    new ForcedGcdPlan(startMs, startMs + WindowMs, slots), null, fillerSlot);
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(arm), arm, "Unknown DotArm.");
        }
    }

    /// <summary>
    /// 判定（§5.3 写死）：按 parse 求和再比 obj_A（单窗 Δ/obj_A 会被整场摊薄），
    /// 方向一致率按有效**窗**算。有效窗 0 ⇒ `no-object`；达到两个门限 ⇒ `lever`；否则 `not-lever`。
    /// </summary>
    internal static Verdict Decide(IReadOnlyList<WindowDelta> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        var validWindows = 0;
        var positiveWindows = 0;
        var sums = new Dictionary<int, (double Delta, double Objective)>();
        foreach (var window in windows)
        {
            if (!window.Valid)
                continue;
            validWindows++;
            if (window.Delta > 0)
                positiveWindows++;
            var aggregate = sums.TryGetValue(window.ParseIndex, out var existing)
                ? (Delta: existing.Delta + window.Delta, existing.Objective)
                : (Delta: window.Delta, window.Objective);
            sums[window.ParseIndex] = aggregate;
        }

        if (validWindows == 0)
            return new Verdict(VerdictMetric, 0d, 0d, 0, 0, "no-object");

        var ratios = new List<double>(sums.Count);
        foreach (var aggregate in sums.Values)
            if (aggregate.Objective > 0)
                ratios.Add(aggregate.Delta / aggregate.Objective);

        var median = Median(ratios);
        var share = (double)positiveWindows / validWindows;
        var lever = ratios.Count > 0 && median >= LeverMedian && share >= LeverPositiveShare;
        return new Verdict(VerdictMetric, median, share, validWindows, sums.Count, lever ? "lever" : "not-lever");
    }

    /// <summary>基线在 `[start, start+20s)` 的 GCD 提交数，以及最后一次的时间（没有时 −1）。</summary>
    internal static (int Count, long LastAtMs) GcdsInWindow(IReadOnlyList<EpisodeTrace> trace, long startMs)
    {
        ArgumentNullException.ThrowIfNull(trace);
        var endMs = startMs + WindowMs;
        var count = 0;
        var lastAtMs = -1L;
        foreach (var entry in trace)
        {
            if (!entry.IsGcd || entry.AtMs < startMs || entry.AtMs >= endMs)
                continue;
            count++;
            if (entry.AtMs > lastAtMs)
                lastAtMs = entry.AtMs;
        }

        return (count, lastAtMs);
    }

    /// <summary>我们自己的猛者窗起点（trace 里 id 101 的 oGCD，按时间升序）。</summary>
    internal static IReadOnlyList<long> OwnWindowStarts(IReadOnlyList<EpisodeTrace> trace)
    {
        ArgumentNullException.ThrowIfNull(trace);
        var starts = new List<long>(4);
        foreach (var entry in trace)
        {
            if (entry.IsGcd || entry.ActionId != RagingStrikesId)
                continue;
            if (starts.Count > 0 && entry.AtMs <= starts[^1])
                continue;
            starts.Add(entry.AtMs);
        }

        return starts;
    }

    // ---------------------------------------------------------------- 实验驱动

    private static EpisodeResult RunBaseline(float[] weights, EpisodeOptions episode, EpisodeScenario scenario) =>
        new BardEpisodeRunner(
                BardPolicy.Create(weights), openerPlanKey: null, pullReady: true)
            .Run(episode, scenario);

    // 臂 B：与 `BardEpisodeRunner(policy, openerPlanKey: null, …, interventions: …)` 在内部装配出的 host
    // 是同一份（plans 只在有 openerPlanKey 时才登记 resolver；这里 null）。显式建 host 只是为了在跑完之后
    // 读 `BanUnaffected` / `ForcedApplied` 的提交回执——runner 不向外暴露 host。
    private static (EpisodeResult Result, PolicyRotationHost Host) RunArmB(
        float[] weights, EpisodeOptions episode, EpisodeScenario scenario, PlannedWindow planned)
    {
        var policy = BardPolicy.Create(weights);
        ForcedGcdPlan[]? plans = planned.Plan is null ? null : [planned.Plan];
        BannedGcdWindow[]? bans = planned.Ban is null ? null : [planned.Ban];
        var interventions = new GcdInterventions(plans, bans);
        var host = new PolicyRotationHost(
            policy, plans: null, openerPlanKey: null,
            interventions: interventions);
        var result = new BardEpisodeRunner(policy, host, pullReady: true, interventions: interventions)
            .Run(episode, scenario);
        return (result, host);
    }

    // 各臂的有效性判据（§5.1 / 追加契约）：
    //   * move-force / clip：计划没有短表，且世界回执里那一发**就是**强制的动作；
    //   * move-natural：没有 plan；窗内必须出现至少一次 Maintain 提交，且 ban 没有"无替代可交"的帧。
    private static (bool Valid, string? Reason) EvaluateArm(
        DotArm arm, EpisodeResult armB, PolicyRotationHost host, PlannedWindow planned)
    {
        if (arm == DotArm.MoveNatural)
        {
            var natural = MaintainsInWindow(armB.Trace, planned.StartMs);
            if (natural.AtMs < 0)
                return (false, "no-natural-refresh");
            if (host.BanUnaffected != 0)
                return (false, "ban-unaffected");
            return (true, null);
        }

        var valid = planned.Plan is { Shortfall: 0, ForcedApplied: 1 };
        return (valid, valid ? null : InvalidReason(planned.Plan!));
    }

    // `WatchWindows` 是只读观测面：带窗的基线必须与不带窗的基线逐位相同。不是容差比较——
    // 一旦不等，说明观测改了行为，窗内期望伤害的分母就不能用在这一场上。
    private static void RequireSameRun(int rank, EpisodeResult baseline, EpisodeResult watch, int expectedWindows)
    {
        if (baseline.ObjectiveValue == watch.ObjectiveValue
            && baseline.ExpectedDamage == watch.ExpectedDamage
            && baseline.PartyBuffDamage == watch.PartyBuffDamage
            && baseline.GcdSubmissions == watch.GcdSubmissions
            && watch.WindowExpectedDamage.Count == expectedWindows)
        {
            return;
        }

        throw new InvalidDataException(
            $"parse rank {rank}: the watch-window run is not bit-identical to its baseline; "
            + "the window readout would be invalid (WatchWindows must be read-only). "
            + $"baseline: objective={baseline.ObjectiveValue:R} expected={baseline.ExpectedDamage:R} "
            + $"partyBuff={baseline.PartyBuffDamage:R} gcd={baseline.GcdSubmissions} "
            + $"trace={baseline.Trace.Count} windows={baseline.WindowExpectedDamage.Count}; "
            + $"watch: objective={watch.ObjectiveValue:R} expected={watch.ExpectedDamage:R} "
            + $"partyBuff={watch.PartyBuffDamage:R} gcd={watch.GcdSubmissions} "
            + $"trace={watch.Trace.Count} windows={watch.WindowExpectedDamage.Count}/{expectedWindows}.");
    }

    private static string InvalidReason(ForcedGcdPlan plan) =>
        plan.Shortfall > 0
            ? "shortfall"
            : plan.ForcedApplied != 1
                ? "forced-not-applied"
                : "invalid";

    private static string ActionName(BardAction action) => BardActions.Of(action).Key.Value;

    private static bool TryMaintain(uint actionId, out BardAction action)
    {
        action = default;
        if (!BardActions.TryFindByCanonicalId(actionId, out var found))
            return false;
        foreach (var maintain in MaintainActions)
        {
            if (found != maintain)
                continue;
            action = found;
            return true;
        }

        return false;
    }

    private static bool TryMaintainId(long actionId, out BardAction action)
    {
        action = default;
        return actionId is > 0 and <= uint.MaxValue && TryMaintain((uint)actionId, out action);
    }

    private static IEnumerable<(long AtMs, BardAction Action)> TraceDots(IReadOnlyList<EpisodeTrace> trace)
    {
        foreach (var entry in trace)
            if (entry.IsGcd && TryMaintain(entry.ActionId, out var action))
                yield return (entry.AtMs, action);
    }

    private static IEnumerable<(long AtMs, BardAction Action)> ParseDots(FflogsReferenceSequence parse)
    {
        foreach (var row in parse.Actions)
            if (TryMaintainId(row.Id, out var action))
                yield return (row.T, action);
    }

    private static IReadOnlyList<long> ParseWindowStarts(FflogsReferenceSequence parse)
    {
        var starts = new List<long>(4);
        foreach (var row in parse.Actions)
        {
            if (row.Id != RagingStrikesId)
                continue;
            if (starts.Count > 0 && row.T <= starts[^1])
                continue;
            starts.Add(row.T);
        }

        return starts;
    }

    // 窗内 GCD 的槽序号：0 起，按基线提交顺序。`clip` 要用"最后一个 Filler 意图的槽"。
    private static int LastFillerSlot(IReadOnlyList<EpisodeTrace> trace, long startMs)
    {
        var endMs = startMs + WindowMs;
        var slot = -1;
        var index = 0;
        foreach (var entry in trace)
        {
            if (!entry.IsGcd || entry.AtMs < startMs || entry.AtMs >= endMs)
                continue;
            if (BardIntentClass.Classify(entry.ActionId) == BardIntent.Filler)
                slot = index;
            index++;
        }

        return slot;
    }

    // 窗内第一次 Maintain 提交（`move-natural` 的"策略自己刷了"判据）与它的总次数。
    private static NaturalReading MaintainsInWindow(IReadOnlyList<EpisodeTrace> trace, long startMs)
    {
        var endMs = startMs + WindowMs;
        var firstAtMs = -1L;
        BardAction? firstAction = null;
        var count = 0;
        foreach (var entry in trace)
        {
            if (!entry.IsGcd || entry.AtMs < startMs || entry.AtMs >= endMs)
                continue;
            if (!TryMaintain(entry.ActionId, out var action))
                continue;
            if (firstAtMs < 0)
            {
                firstAtMs = entry.AtMs;
                firstAction = action;
            }

            count++;
        }

        return firstAtMs < 0
            ? NaturalReading.None
            : new NaturalReading(firstAtMs, ActionName(firstAction!.Value), firstAtMs - startMs, count);
    }

    private static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
            return 0;
        var sorted = values.OrderBy(static value => value).ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2d;
    }

    private static double Round(double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero);

    private static string DescribeCounts(IReadOnlyDictionary<string, int> counts) =>
        counts.Count == 0 ? "-" : string.Join(" ", counts.Select(pair => $"{pair.Key}={pair.Value}"));

    private static double? Mean(IEnumerable<double?> values)
    {
        var count = 0;
        var sum = 0d;
        foreach (var value in values)
        {
            if (value is not { } actual)
                continue;
            count++;
            sum += actual;
        }

        return count == 0 ? null : sum / count;
    }

    // ---------------------------------------------------------------- 读数的两侧

    /// <summary>
    /// 一侧 DoT 提交的读数：偏移分桶、每窗发数、动作分解。`ours` 与 `parse` 各一份，
    /// 结构相同但**窗也各算各的**（§2：两侧各用自己的猛者起点）。
    /// </summary>
    private sealed class SideReading
    {
        public int[] Buckets { get; } = new int[BucketCount];

        public int OutsideBefore { get; private set; }

        public int OutsideAfter { get; private set; }

        public int NoWindow { get; private set; }

        public int Total { get; private set; }

        public List<long> WindowStarts { get; } = new();

        public List<int> PerWindowCounts { get; } = new();

        public Dictionary<string, int> ByAction { get; } = new(StringComparer.Ordinal)
        {
            ["stormbite"] = 0,
            ["caustic-bite"] = 0,
            ["iron-jaws"] = 0,
        };

        public static SideReading Read(
            IReadOnlyList<long> windowStarts, IEnumerable<(long AtMs, BardAction Action)> submissions)
        {
            var reading = new SideReading();
            reading.WindowStarts.AddRange(windowStarts);
            // 窗起点按时间升序，最近窗的 tie 才有确定答案（先到的那一窗）。
            reading.WindowStarts.Sort();
            reading.PerWindowCounts.AddRange(Enumerable.Repeat(0, reading.WindowStarts.Count));
            foreach (var (atMs, action) in submissions)
                reading.Add(atMs, action);
            return reading;
        }

        public void Merge(SideReading other)
        {
            for (var index = 0; index < Buckets.Length; index++)
                Buckets[index] += other.Buckets[index];
            OutsideBefore += other.OutsideBefore;
            OutsideAfter += other.OutsideAfter;
            NoWindow += other.NoWindow;
            Total += other.Total;
            WindowStarts.AddRange(other.WindowStarts);
            PerWindowCounts.AddRange(other.PerWindowCounts);
            foreach (var (name, count) in other.ByAction)
                ByAction[name] = ByAction.GetValueOrDefault(name) + count;
        }

        private void Add(long atMs, BardAction action)
        {
            Total++;
            var name = ActionName(action);
            ByAction[name] = ByAction.GetValueOrDefault(name) + 1;
            if (WindowStarts.Count == 0)
            {
                NoWindow++;
                return;
            }

            // 最近窗 = 起点时间差绝对值最小；tie 取更早的窗（列表已升序，严格小于才换）。
            var nearest = WindowStarts[0];
            var best = Math.Abs(atMs - nearest);
            for (var index = 1; index < WindowStarts.Count; index++)
            {
                var distance = Math.Abs(atMs - WindowStarts[index]);
                if (distance >= best)
                    continue;
                best = distance;
                nearest = WindowStarts[index];
            }

            var offset = atMs - nearest;
            if (offset < HistogramFromMs)
                OutsideBefore++;
            else if (offset >= HistogramToMs)
                OutsideAfter++;
            else
                Buckets[(int)((offset - HistogramFromMs) / BucketWidthMs)]++;

            // 每窗发数：按窗自己的 [start, start+20s) 判（窗不重叠，所以一发最多进一窗；
            // 不假设不重叠——重叠时两窗各记一次，读数仍然是"这一窗里有几发"）。
            for (var index = 0; index < WindowStarts.Count; index++)
                if (atMs >= WindowStarts[index] && atMs < WindowStarts[index] + WindowMs)
                    PerWindowCounts[index]++;
        }
    }

    // ---------------------------------------------------------------- 报告

    private static Dictionary<string, object?> BuildJson(
        string axis,
        string? weightsPath,
        IReadOnlyList<FflogsReferenceSequence> parses,
        FightSchedule schedule,
        int windowsPerParse,
        IReadOnlyList<ArmReport> reports,
        SideReading ours,
        SideReading parseSide)
    {
        var ratio = parseSide.Total > 0 ? (double?)ours.Total / parseSide.Total : null;
        return new Dictionary<string, object?>
        {
            ["command"] = "dot-timing",
            ["axis"] = axis,
            ["weights"] = weightsPath ?? "(embedded prior)",
            ["parses"] = parses.Count,
            ["model"] = new Dictionary<string, object?>
            {
                ["opener"] = "none",
                ["windowMs"] = WindowMs,
                ["lookbackMs"] = LookbackMs,
                ["windowsPerParse"] = windowsPerParse,
                ["schedule"] = schedule.Describe(),
                ["duration"] = "per parse: each episode uses that parse's recorded duration",
                ["arms"] = reports.ToDictionary(
                    report => ArmName(report.Arm),
                    report => (object?)ArmDescription(report.Arm)),
                ["notes"] = new object?[]
                {
                    "arm A (baseline, shared by every arm): opener=none, same axis, same weights, that parse's duration.",
                    "move-force: ban [tPre, lastAtMs) and force the window's last GCD slot (old arm, kept as a control).",
                    "move-natural: ban [tPre, start) only; no forced plan. Valid iff a Maintain GCD is submitted inside [start, start+20s) and BanUnaffected == 0.",
                    "clip: no ban; force the same DoT into the window's last Filler-intent GCD slot (early refresh). Valid iff Shortfall == 0 and ForcedApplied == 1.",
                    "Hook cost (plan section 4.2): the policy records its argmax before the host substitutes/forces it. The delta therefore includes this known policy-state perturbation, not only the DoT snapshot value; deltaExpected/deltaPartyBuff are reported separately so the decomposition is visible.",
                    "preWindowDotIsFirst marks windows whose pre-window DoT is the episode's first DoT submission (our first raging-strikes window can open under 1 s, so that row moves the opening application, not a refresh).",
                    "Each arm is judged with the same pre-registered §5.3 gate; no arm selection is made after seeing results.",
                },
            },
            // E1.0：两侧各用自己的猛者窗；ratio 的分母是**解析侧** DoT 提交总数。
            ["e1_0"] = new Dictionary<string, object?>
            {
                ["ours"] = SideJson(ours),
                ["parse"] = SideJson(parseSide),
                ["ratio"] = new Dictionary<string, object?>
                {
                    ["value"] = ratio is null ? null : Round(ratio.Value, 4),
                    ["numerator"] = ours.Total,
                    ["denominator"] = parseSide.Total,
                    ["definition"] = "ours/parse",
                    ["denominatorLabel"] = "parse-side DoT submissions (recorded casts)",
                },
                ["note"] = "ours = one policy episode per parse (opener=none, that parse's duration); "
                           + "parse = recorded casts. Each side's offsets are relative to its OWN raging-strikes starts.",
            },
            // E1.1：三个臂各自一份 windows/perParse/verdict；invalid 与 skipped 都保留在数组里。
            ["arms"] = reports.ToDictionary(
                report => ArmName(report.Arm),
                ArmJson),
        };
    }

    private static Dictionary<string, object?> ArmJson(ArmReport report)
    {
        var verdict = Decide(report.Deltas);
        var payload = new Dictionary<string, object?>
        {
            ["arm"] = ArmName(report.Arm),
            ["description"] = ArmDescription(report.Arm),
            ["windows"] = report.Windows.Select(row => row.ToJson()).ToArray(),
            ["perParse"] = report.PerParse,
            ["verdict"] = VerdictJson(verdict, report),
            ["deltaSummary"] = DeltaSummaryJson(report.Windows),
        };
        if (report.Arm == DotArm.MoveNatural)
            payload["naturalRefresh"] = NaturalRefreshJson(report.Windows);
        return payload;
    }

    private static Dictionary<string, object?> VerdictJson(Verdict verdict, ArmReport report) => new()
    {
        ["metric"] = verdict.Metric,
        ["median"] = verdict.ValidWindows == 0 ? null : Round(verdict.Median, 6),
        ["positiveShare"] = verdict.ValidWindows == 0 ? null : Round(verdict.PositiveShare, 6),
        ["validWindows"] = verdict.ValidWindows,
        ["parsesWithValidWindows"] = verdict.ParsesWithValidWindows,
        ["openingDotWindows"] = report.Windows.Count(row => row.PreWindowDotIsFirst),
        ["verdict"] = verdict.Value,
        ["skipped"] = report.Skipped.ToDictionary(pair => pair.Key, pair => (object?)pair.Value),
        ["invalid"] = report.Invalid.ToDictionary(pair => pair.Key, pair => (object?)pair.Value),
        ["gate"] = Gate,
    };

    private static Dictionary<string, object?> DeltaSummaryJson(IReadOnlyList<WindowRow> rows)
    {
        var valid = rows.Where(row => row.Valid).ToArray();
        return new Dictionary<string, object?>
        {
            ["validWindows"] = valid.Length,
            ["meanDelta"] = Mean(valid.Select(row => row.Delta)),
            ["meanDeltaExpected"] = Mean(valid.Select(row => row.DeltaExpected)),
            ["meanDeltaPartyBuff"] = Mean(valid.Select(row => row.DeltaPartyBuff)),
            ["meanDeltaDot"] = Mean(valid.Select(row => row.DeltaDot)),
            ["meanDeltaUptime"] = Mean(valid.Select(row => row.DeltaUptime)),
            ["meanDeltaOfObj"] = Mean(valid.Select(row => row.DeltaOfObj)),
            ["meanDeltaOfWindow"] = Mean(valid.Select(row => row.DeltaOfWindow)),
        };
    }

    // `move-natural` 的 naturalRefresh 分布：偏移相对窗起点（0..20 s），另给 2 秒桶。
    private static Dictionary<string, object?> NaturalRefreshJson(IReadOnlyList<WindowRow> rows)
    {
        var offsets = new List<double>();
        var buckets = new int[WindowMs / BucketWidthMs];
        foreach (var row in rows)
        {
            if (row.Natural.OffsetMs is not { } offset)
                continue;
            offsets.Add(offset);
            if (offset >= 0 && offset < WindowMs)
                buckets[(int)(offset / BucketWidthMs)]++;
        }

        offsets.Sort();
        var bucketJson = new object?[buckets.Length];
        for (var index = 0; index < buckets.Length; index++)
        {
            bucketJson[index] = new Dictionary<string, object?>
            {
                ["fromMs"] = index * BucketWidthMs,
                ["toMs"] = (index + 1) * BucketWidthMs,
                ["count"] = buckets[index],
            };
        }

        return new Dictionary<string, object?>
        {
            ["foundWindows"] = offsets.Count,
            ["windows"] = rows.Count,
            ["meanOffsetMs"] = offsets.Count == 0 ? null : Round(offsets.Average(), 1),
            ["medianOffsetMs"] = offsets.Count == 0 ? null : Round(Median(offsets), 1),
            ["minOffsetMs"] = offsets.Count == 0 ? null : Round(offsets[0], 1),
            ["maxOffsetMs"] = offsets.Count == 0 ? null : Round(offsets[^1], 1),
            ["buckets"] = bucketJson,
        };
    }

    private static Dictionary<string, object?> SideJson(SideReading side)
    {
        var buckets = new object?[BucketCount];
        for (var index = 0; index < BucketCount; index++)
        {
            var fromMs = HistogramFromMs + index * BucketWidthMs;
            buckets[index] = new Dictionary<string, object?>
            {
                ["fromMs"] = fromMs,
                ["toMs"] = fromMs + BucketWidthMs,
                ["count"] = side.Buckets[index],
            };
        }

        var zero = 0;
        var one = 0;
        var twoPlus = 0;
        foreach (var count in side.PerWindowCounts)
        {
            if (count == 0)
                zero++;
            else if (count == 1)
                one++;
            else
                twoPlus++;
        }

        return new Dictionary<string, object?>
        {
            ["bucketWidthMs"] = BucketWidthMs,
            ["buckets"] = buckets,
            ["outsideBefore"] = side.OutsideBefore,
            ["outsideAfter"] = side.OutsideAfter,
            ["noWindow"] = side.NoWindow,
            ["total"] = side.Total,
            ["byAction"] = side.ByAction.ToDictionary(pair => pair.Key, pair => (object?)pair.Value),
            ["windows"] = side.WindowStarts.Count,
            ["windowStartsMs"] = side.WindowStarts.ToArray(),
            ["perWindowDotCounts"] = side.PerWindowCounts.ToArray(),
            ["inWindow"] = side.PerWindowCounts.Sum(),
            ["perWindow"] = new Dictionary<string, object?>
            {
                ["zero"] = zero,
                ["one"] = one,
                ["twoPlus"] = twoPlus,
            },
        };
    }

    private static void WriteJson(string path, Dictionary<string, object?> payload)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        File.WriteAllText(fullPath, JsonSerializer.Serialize(payload, options));
    }

    private static void PrintReport(
        SideReading ours, SideReading parseSide, IReadOnlyList<ArmReport> reports)
    {
        Console.WriteLine();
        Console.WriteLine("== E1.0 DoT GCDs vs the nearest own raging-strikes window start (2 s buckets) ==");
        Console.WriteLine($"  {"offset",-14}{"ours",6}{"parse",8}");
        for (var bucket = 0; bucket < BucketCount; bucket++)
        {
            var fromMs = HistogramFromMs + bucket * BucketWidthMs;
            var label = $"[{fromMs / 1000},{fromMs / 1000 + 2})";
            Console.WriteLine($"  {label,-14}{ours.Buckets[bucket],6}{parseSide.Buckets[bucket],8}");
        }

        Console.WriteLine($"  {"<-8s",-14}{ours.OutsideBefore,6}{parseSide.OutsideBefore,8}");
        Console.WriteLine($"  {">=+22s",-14}{ours.OutsideAfter,6}{parseSide.OutsideAfter,8}");
        Console.WriteLine($"  {"no-window",-14}{ours.NoWindow,6}{parseSide.NoWindow,8}");
        Console.WriteLine($"  {"total",-14}{ours.Total,6}{parseSide.Total,8}");
        PrintWindowDistribution("ours", ours);
        PrintWindowDistribution("parse", parseSide);
        Console.WriteLine(
            $"  actions ours: {DescribeActions(ours)} | parse: {DescribeActions(parseSide)}");
        var ratio = parseSide.Total > 0 ? (double?)ours.Total / parseSide.Total : null;
        Console.WriteLine(ratio is null
            ? $"  ratio ours/parse = {ours.Total}/0 (undefined: the parse side has no DoT submissions)"
            : $"  ratio ours/parse = {ours.Total}/{parseSide.Total} = {ratio.Value.ToString("0.000", CultureInfo.InvariantCulture)} "
              + "(denominator = parse-side DoT submissions)");

        foreach (var report in reports)
            PrintArm(report);
    }

    private static void PrintArm(ArmReport report)
    {
        var verdict = Decide(report.Deltas);
        Console.WriteLine();
        Console.WriteLine($"== E1.1 [{ArmName(report.Arm)}] {ArmDescription(report.Arm)} ==");
        Console.WriteLine(
            "  rank win  startMs tPreMs dotAction    n  lastAtMs valid       delta    d/objA   d/window  dPotency  dUptime  "
            + "forced/miss/short/ban  note");
        foreach (var row in report.Windows)
            Console.WriteLine(DescribeWindowRow(row));

        Console.WriteLine(
            $"verdict[{ArmName(report.Arm)}]: metric={verdict.Metric} "
            + $"median={(verdict.ValidWindows == 0 ? "n/a" : verdict.Median.ToString("P3", CultureInfo.InvariantCulture))} "
            + $"positiveShare={(verdict.ValidWindows == 0 ? "n/a" : verdict.PositiveShare.ToString("P1", CultureInfo.InvariantCulture))} "
            + $"validWindows={verdict.ValidWindows} parsesWithValidWindows={verdict.ParsesWithValidWindows} "
            + $"-> {verdict.Value}");
        var summary = DeltaSummaryJson(report.Windows);
        Console.WriteLine(
            $"  delta means (valid={summary["validWindows"]}): "
            + $"total={FormatMean(summary["meanDelta"])} expected={FormatMean(summary["meanDeltaExpected"])} "
            + $"partyBuff={FormatMean(summary["meanDeltaPartyBuff"])} dot={FormatMean(summary["meanDeltaDot"])} "
            + $"uptime={FormatPercent(summary["meanDeltaUptime"])} "
            + $"d/objA={FormatPercent(summary["meanDeltaOfObj"])} d/window={FormatPercent(summary["meanDeltaOfWindow"])}");
        Console.WriteLine($"  skipped: {DescribeCounts(report.Skipped)}");
        Console.WriteLine($"  invalid: {DescribeCounts(report.Invalid)}");
        if (report.Arm == DotArm.MoveNatural)
        {
            var natural = NaturalRefreshJson(report.Windows);
            Console.WriteLine(
                $"  natural refresh: found={natural["foundWindows"]}/{natural["windows"]} "
                + $"meanOffset={natural["meanOffsetMs"]}ms medianOffset={natural["medianOffsetMs"]}ms "
                + $"min={natural["minOffsetMs"]}ms max={natural["maxOffsetMs"]}ms");
            var buckets = (object?[])natural["buckets"]!;
            var parts = new List<string>(buckets.Length);
            for (var index = 0; index < buckets.Length; index++)
            {
                var bucket = (Dictionary<string, object?>)buckets[index]!;
                parts.Add($"[{index * 2},{index * 2 + 2})={bucket["count"]}");
            }

            Console.WriteLine($"    offsets by 2 s bucket: {string.Join(" ", parts)}");
        }
    }

    private static string FormatMean(object? value) =>
        value is double actual ? actual.ToString("0.0", CultureInfo.InvariantCulture) : "n/a";

    private static string FormatPercent(object? value) =>
        value is double actual ? actual.ToString("P3", CultureInfo.InvariantCulture) : "n/a";

    private static void PrintWindowDistribution(string label, SideReading side)
    {
        var zero = 0;
        var one = 0;
        var twoPlus = 0;
        foreach (var count in side.PerWindowCounts)
        {
            if (count == 0)
                zero++;
            else if (count == 1)
                one++;
            else
                twoPlus++;
        }

        Console.WriteLine(
            $"  per-window DoT count ({label}): windows={side.WindowStarts.Count} zero={zero} one={one} "
            + $"twoPlus={twoPlus} inWindow={side.PerWindowCounts.Sum()}");
    }

    private static string DescribeActions(SideReading side) =>
        string.Join(" ", side.ByAction.Select(pair => $"{pair.Key}={pair.Value}"));

    private static string DescribeWindowRow(WindowRow row)
    {
        static string Number(double? value, string format) =>
            value is { } actual ? actual.ToString(format, CultureInfo.InvariantCulture) : "-";

        var tPre = row.TPreMs?.ToString(CultureInfo.InvariantCulture) ?? "-";
        var lastAt = row.LastAtMs?.ToString(CultureInfo.InvariantCulture) ?? "-";
        var dot = row.DotAction ?? "-";
        var counters = row.ForcedApplied is { } forced
            ? $"{forced}/{row.ForcedMisses}/{row.Shortfall}/{row.BanUnaffected}"
            : "-";
        var notes = new List<string>(4);
        if (row.Reason is { } reason)
            notes.Add(reason);
        if (row.PreWindowDotIsFirst)
            notes.Add("opening-dot");
        if (row.FillerSlot is { } fillerSlot)
            notes.Add($"fillerSlot={fillerSlot}");
        if (row.Natural.AtMs is { } naturalAt)
            notes.Add($"natural={naturalAt}ms/{row.Natural.Action}({row.Natural.Count})");
        if (row.Arm == DotArm.MoveNatural && row.BanUnaffected is { } banUnaffected && banUnaffected != 0)
            notes.Add($"banUnaffected={banUnaffected}");
        return string.Format(
            CultureInfo.InvariantCulture,
            "  {0,4} {1,3} {2,8} {3,6} {4,-11} {5,3} {6,9} {7,-5} {8,11} {9,9} {10,10} {11,9} {12,8} "
            + "{13,-30} {14}",
            row.Rank,
            row.WindowIndex,
            row.StartMs,
            tPre,
            dot,
            row.N,
            lastAt,
            row.Valid ? "yes" : "no",
            Number(row.Delta, "+0.0;-0.0;0.0"),
            Number(row.DeltaOfObj, "+0.000%;-0.000%;0.000%"),
            Number(row.DeltaOfWindow, "+0.000%;-0.000%;0.000%"),
            Number(row.DeltaDot, "+0.0;-0.0;0.0"),
            Number(row.DeltaUptime, "+0.000%;-0.000%;0.000%"),
            counters,
            string.Join(" ", notes));
    }

    // ---------------------------------------------------------------- 报告里的行与判定值

    /// <summary>一条 parse 的待反事实窗（`BuildWindowPlan` 的产物；`Plan`/`Ban` 按臂可空）。</summary>
    internal readonly record struct PlannedWindow(
        DotArm Arm,
        long StartMs,
        int GcdCount,
        long LastAtMs,
        long TPreMs,
        BardAction DotAction,
        ForcedGcdPlan? Plan,
        BannedGcdWindow? Ban,
        int FillerSlot);

    /// <summary>判定用的逐窗读数：Δ、臂 A 的目标值、是否有效。</summary>
    internal readonly record struct WindowDelta(
        int ParseIndex,
        double Delta,
        double Objective,
        bool Valid = true);

    /// <summary>§5.3 的判定结果（`verdict` 是 `lever` / `not-lever` / `no-object`）。</summary>
    internal readonly record struct Verdict(
        string Metric,
        double Median,
        double PositiveShare,
        int ValidWindows,
        int ParsesWithValidWindows,
        string Value);

    /// <summary>`move-natural` 的自然刷新：绝对时刻、动作名、相对窗起点的偏移、窗内次数。</summary>
    internal readonly record struct NaturalReading(
        long? AtMs,
        string? Action,
        long? OffsetMs,
        int? Count)
    {
        public static NaturalReading None => new(null, null, null, null);
    }

    /// <summary>一个臂的累积读数（windows / perParse / 判定输入 / skip 与 invalid 计数）。</summary>
    private sealed class ArmReport
    {
        public ArmReport(DotArm arm) => Arm = arm;

        public DotArm Arm { get; }

        public List<WindowRow> Windows { get; } = [];

        public List<Dictionary<string, object?>> PerParse { get; } = [];

        public List<WindowDelta> Deltas { get; } = [];

        public SortedDictionary<string, int> Skipped { get; } = new(StringComparer.Ordinal);

        public SortedDictionary<string, int> Invalid { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>逐窗表的一行（JSON 与 console 共用；skipped 行只有前半段）。</summary>
    private sealed record WindowRow(
        DotArm Arm,
        int Parse,
        int Rank,
        int WindowIndex,
        long StartMs,
        long? TPreMs,
        string? DotAction,
        int N,
        long? LastAtMs,
        bool Valid,
        string? Reason,
        double? Delta,
        double? DeltaOfObj,
        double? DeltaDot,
        double? DeltaUptime,
        double? WindowExpectedDamage,
        double? DeltaOfWindow,
        int? ForcedApplied,
        int? ForcedMisses,
        int? Shortfall,
        int? BanUnaffected,
        double? ObjectiveA,
        double? ObjectiveB,
        bool PreWindowDotIsFirst,
        double? DeltaExpected,
        double? DeltaPartyBuff,
        int? FillerSlot,
        NaturalReading Natural)
    {
        public static WindowRow CreateSkipped(
            DotArm arm, int parse, int rank, int windowIndex, long startMs, int n, long? lastAtMs, string reason) =>
            new(arm, parse, rank, windowIndex, startMs, null, null, n, lastAtMs, false, reason,
                null, null, null, null, null, null, null, null, null, null, null, null, false, null, null, null,
                NaturalReading.None);

        public static WindowRow CreateForced(
            DotArm arm,
            int parse,
            int rank,
            int windowIndex,
            long startMs,
            PlannedWindow planned,
            EpisodeResult armA,
            EpisodeResult armB,
            PolicyRotationHost host,
            double delta,
            double windowExpectedDamage,
            bool valid,
            string? reason)
        {
            var plan = planned.Plan!;
            return new WindowRow(
                arm, parse, rank, windowIndex, startMs, planned.TPreMs, ActionNameOf(planned.DotAction),
                planned.GcdCount, planned.LastAtMs, valid, reason,
                delta,
                armA.ObjectiveValue > 0 ? delta / armA.ObjectiveValue : null,
                armB.DotPotency - armA.DotPotency,
                armB.DotUptime - armA.DotUptime,
                windowExpectedDamage,
                windowExpectedDamage > 0 ? delta / windowExpectedDamage : null,
                plan.ForcedApplied,
                plan.ForcedMisses,
                plan.Shortfall,
                host.BanUnaffected,
                armA.ObjectiveValue,
                armB.ObjectiveValue,
                FirstDotAtMs(armA.Trace) == planned.TPreMs,
                armB.ExpectedDamage - armA.ExpectedDamage,
                armB.PartyBuffDamage - armA.PartyBuffDamage,
                arm == DotArm.Clip ? planned.FillerSlot : null,
                NaturalReading.None);
        }

        public static WindowRow CreateNatural(
            int parse,
            int rank,
            int windowIndex,
            long startMs,
            PlannedWindow planned,
            EpisodeResult armA,
            EpisodeResult armB,
            PolicyRotationHost host,
            double delta,
            double windowExpectedDamage,
            bool valid,
            string? reason,
            NaturalReading natural) =>
            new(DotArm.MoveNatural, parse, rank, windowIndex, startMs, planned.TPreMs,
                ActionNameOf(planned.DotAction), planned.GcdCount, planned.LastAtMs, valid, reason,
                delta,
                armA.ObjectiveValue > 0 ? delta / armA.ObjectiveValue : null,
                armB.DotPotency - armA.DotPotency,
                armB.DotUptime - armA.DotUptime,
                windowExpectedDamage,
                windowExpectedDamage > 0 ? delta / windowExpectedDamage : null,
                null, null, null,
                host.BanUnaffected,
                armA.ObjectiveValue,
                armB.ObjectiveValue,
                FirstDotAtMs(armA.Trace) == planned.TPreMs,
                armB.ExpectedDamage - armA.ExpectedDamage,
                armB.PartyBuffDamage - armA.PartyBuffDamage,
                null,
                natural);

        public Dictionary<string, object?> ToJson() => new()
        {
            ["arm"] = ArmName(Arm),
            ["parse"] = Parse,
            ["rank"] = Rank,
            ["windowIndex"] = WindowIndex,
            ["startMs"] = StartMs,
            ["tPreMs"] = TPreMs,
            ["dotAction"] = DotAction,
            ["n"] = N,
            ["lastAtMs"] = LastAtMs,
            ["valid"] = Valid,
            ["reason"] = Reason,
            ["preWindowDotIsFirst"] = PreWindowDotIsFirst,
            ["delta"] = Delta is { } delta ? Round(delta, 2) : null,
            ["deltaOfObj"] = DeltaOfObj is { } ofObj ? Round(ofObj, 6) : null,
            ["deltaDot"] = DeltaDot is { } dot ? Round(dot, 2) : null,
            ["deltaUptime"] = DeltaUptime is { } uptime ? Round(uptime, 6) : null,
            ["windowExpectedDamage"] = WindowExpectedDamage is { } expected ? Round(expected, 2) : null,
            ["deltaOfWindow"] = DeltaOfWindow is { } ofWindow ? Round(ofWindow, 6) : null,
            ["forcedApplied"] = ForcedApplied,
            ["forcedMisses"] = ForcedMisses,
            ["shortfall"] = Shortfall,
            ["banUnaffected"] = BanUnaffected,
            ["objectiveA"] = ObjectiveA is { } objectiveA ? Round(objectiveA, 2) : null,
            ["objectiveB"] = ObjectiveB is { } objectiveB ? Round(objectiveB, 2) : null,
            ["deltaExpected"] = DeltaExpected is { } deltaExpected ? Round(deltaExpected, 2) : null,
            ["deltaPartyBuff"] = DeltaPartyBuff is { } deltaPartyBuff ? Round(deltaPartyBuff, 2) : null,
            ["fillerSlot"] = FillerSlot,
            ["naturalRefreshAtMs"] = Natural.AtMs,
            ["naturalRefreshAction"] = Natural.Action,
            ["naturalRefreshOffsetMs"] = Natural.OffsetMs,
            ["naturalRefreshCount"] = Natural.Count,
        };

        private static long FirstDotAtMs(IReadOnlyList<EpisodeTrace> trace)
        {
            var first = -1L;
            foreach (var entry in trace)
            {
                if (!entry.IsGcd || !TryMaintain(entry.ActionId, out _))
                    continue;
                if (first < 0 || entry.AtMs < first)
                    first = entry.AtMs;
            }

            return first;
        }

        private static string ActionNameOf(BardAction action) => ActionName(action);
    }
}
