using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// D1 的驱动：把参考集的每条 parse 放进世界重放（<see cref="DecisionReplayHost"/> + 生产调度器），
/// 在每个「GCD 就绪且日志 GCD 施法到点」的帧上录一条决策点，其余日志 GCD 施法按类记例外。
///
/// **只读**：不改策略、权重、世界与时间轴；唯一的接缝是 B6 已有的重放 host 与 E2 已有的候选观测面。
/// 每条 parse 一个独立世界/策略；parse 之间可并行（结果按序号装配，输出逐字节确定）。
/// </summary>
internal static class DecisionDatasetRunner
{
    /// <summary>GCD 复唱中位数的接受区间（与 B6 的 `MedianGcd` 同一口径）。</summary>
    private const long MinGcdIntervalMs = 1_500;

    private const long MaxGcdIntervalMs = 3_500;

    /// <summary>少于这么多个 GCD 间隔样本就不覆盖复唱（世界用默认值）——与 B6 同一条线。</summary>
    private const int MinGcdIntervalSamples = 10;

    /// <summary>一个副本的 D1 + 原始 JSONL 文本（一次跑完，落盘与校验用同一份字节）。</summary>
    internal sealed record FightRun(FightDecisionReading Reading, string Jsonl);

    /// <summary>跑一个副本（= 一个参考集）的全部 parse。</summary>
    /// <param name="set">参考集名（`reference` / `reference-101` / `reference-102`）。</param>
    /// <param name="fight">副本 id（`lindwurm` / `m1s` / `m2s`），同时也是 boss 轴 id。</param>
    /// <param name="parses">按 rank 升序的 parse（调用方已截断）。</param>
    /// <param name="schedule">这一场的 boss 轴。</param>
    /// <param name="weights">10 维基因组。</param>
    /// <param name="stepMs">世界步长（100 = 生产节奏）。</param>
    /// <param name="workers">并行 parse 数。</param>
    internal static FightRun RunFight(
        string set,
        string fight,
        IReadOnlyList<FflogsReferenceSequence> parses,
        FightSchedule schedule,
        float[] weights,
        int stepMs,
        int workers)
    {
        ArgumentNullException.ThrowIfNull(parses);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(weights);
        if (workers < 1)
            throw new ArgumentOutOfRangeException(nameof(workers), workers, "--workers must be at least 1.");
        var readings = new ParseDecisionReading[parses.Count];
        Parallel.For(
            0,
            parses.Count,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Min(workers, Math.Max(1, parses.Count)) },
            ordinal => readings[ordinal] = RunParse(ordinal, parses[ordinal], schedule, weights, stepMs));
        var reading = new FightDecisionReading(set, fight, readings);
        return new FightRun(reading, DecisionJson.WriteDataset(reading));
    }

    /// <summary>跑一条 parse：一次重放 + 影子策略观察 + 事后对账。</summary>
    internal static ParseDecisionReading RunParse(
        int ordinal,
        FflogsReferenceSequence parse,
        FightSchedule schedule,
        float[] weights,
        int stepMs)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(weights);
        var durationMs = checked((int)Math.Min(int.MaxValue, Math.Max(1L, parse.DurationMs)));
        var gcdDurationMs = MedianGcd(parse.Actions);
        var scenario = EpisodeScenario.Free with { DurationMs = durationMs };
        var options = new EpisodeOptions(
            DurationMs: durationMs,
            StepMs: stepMs,
            EvaluationsPerStep: 2,
            Schedule: schedule,
            // B6 canonical 臂同一条运气脚本：鹰眼 / 诗心按**记录**推，重放的状态才贴人类那一场
            // （世界内置节拍会让绝峰箭/完美音调在错误的帧上不可用，那是重放假设，不是策略的错）。
            ProcScript: ProcScriptDeriver.Derive(parse.Actions));
        var policy = BardPolicy.Create(options.ToPolicyOptions(weights));
        policy.Reset();
        policy.Timeline = BardEpisodeRunner.ToTimeline(schedule);
        DecisionReplayHost? host = null;
        var runner = new BardEpisodeRunner(
            world =>
            {
                host = new DecisionReplayHost(parse.Actions, world, policy, schedule, probe: true);
                return host;
            },
            pullReady: true,
            gcdDurationMs: gcdDurationMs);
        var episode = runner.Run(options, scenario);
        if (host is null)
            throw new InvalidOperationException("the decision replay host was not built.");

        var accepted = new List<EpisodeTrace>(episode.Trace.Count);
        foreach (var entry in episode.Trace)
        {
            if (entry.IsGcd)
                accepted.Add(entry);
        }

        var points = new List<DecisionPoint>(accepted.Count);
        var exceptions = new List<DecisionException>();
        var acceptedIndex = 0;
        var logGcdCasts = 0;
        var executable = 0;
        var unmapped = 0;
        var unsubmitted = 0;
        var attemptIndex = 0;
        foreach (var row in parse.Actions)
        {
            if (!string.Equals(row.Kind, "gcd", StringComparison.Ordinal))
                continue;
            logGcdCasts++;
            if (!row.Mapped || !DirectWorldReplay.IsExecutable(row.Id))
            {
                unmapped++;
                exceptions.Add(new DecisionException(
                    DecisionExceptionKind.Unmapped,
                    row.T,
                    (uint)Math.Clamp(row.Id, 0, uint.MaxValue),
                    DecisionDatasetRunner.WindowAt(schedule, row.T),
                    null,
                    "the log cast has no executable action in the world table"));
                continue;
            }

            executable++;
            if (attemptIndex >= host.GcdAttempts.Count)
            {
                unsubmitted++;
                exceptions.Add(new DecisionException(
                    DecisionExceptionKind.Unsubmitted,
                    row.T,
                    (uint)row.Id,
                    WindowAt(schedule, row.T),
                    null,
                    "no replay frame reached this cast (beyond the replay horizon)"));
                continue;
            }

            var attempt = host.GcdAttempts[attemptIndex++];
            var reason = host.Rejections.TryGetValue(attemptIndex - 1, out var rejection) ? rejection : null;
            var acceptedHere = acceptedIndex < accepted.Count
                               && accepted[acceptedIndex].ActionId == attempt.ActionId
                               && accepted[acceptedIndex].AtMs == attempt.AtMs;
            var exception = Classify(attempt, reason);
            if (exception is not null)
            {
                exceptions.Add(exception);
                continue;
            }

            if (acceptedHere)
                acceptedIndex++;
            var probe = attempt.Probe
                        ?? throw new InvalidDataException(
                            "a decidable frame has no policy probe; the shadow observer did not run.");
            if (!BardActions.TryFindByCanonicalId(attempt.ActionId, out var human))
            {
                throw new InvalidDataException(
                    $"the executable log cast {attempt.ActionId} does not map to a catalog action.");
            }

            var humanRank = Rank(probe.Candidates, attempt.ActionId);
            points.Add(new DecisionPoint(
                ordinal,
                points.Count,
                attempt.AtMs,
                attempt.RecordedAtMs,
                attempt.Window,
                probe,
                attempt.ActionId,
                human,
                humanRank,
                humanRank is not null,
                acceptedHere,
                acceptedHere ? null : reason));
        }

        var applied = 0;
        var matches = 0;
        var inCandidates = 0;
        foreach (var point in points)
        {
            if (!point.HumanApplied)
                continue;
            applied++;
            if (point.Probe.Chosen == point.Human)
                matches++;
            if (point.HumanInCandidates)
                inCandidates++;
        }

        var lags = new long[points.Count];
        var lagBeyond = 0;
        var lagHalf = 0;
        for (var index = 0; index < points.Count; index++)
        {
            lags[index] = points[index].AtMs - points[index].LogAtMs;
            if (lags[index] > 100)
                lagBeyond++;
            if (lags[index] > 500)
                lagHalf++;
        }

        Array.Sort(lags);
        return new ParseDecisionReading(
            ordinal, parse, gcdDurationMs, points, exceptions, logGcdCasts,
            WorldAcceptedGcds: accepted.Count,
            WorldGcdSubmissions: episode.GcdSubmissions)
        {
            UnexecutableGcdCasts = unmapped,
            UnsubmittedGcdCasts = unsubmitted,
            ExecutableGcdCasts = executable,
            LagP50Ms = Percentile(lags, 0.50d),
            LagP90Ms = Percentile(lags, 0.90d),
            LagMaxMs = lags.Length == 0 ? 0 : lags[^1],
            LagBeyondFrame = lagBeyond,
            LagBeyondHalfSecond = lagHalf,
            Agreement = applied == 0 ? 0d : (double)matches / applied,
            HumanInCandidates = applied == 0 ? 0d : (double)inCandidates / applied,
            Matches = matches,
        };
    }

    // 这一发日志 GCD 施法是不是落在**不可决策**的帧上（死亡 / 停手 / 无目标 / 不可选中 / 黑名单 /
    // 世界还没就绪）。返回 null = 帧可决策：世界拒了人那一发只是动作级原因（proc / 充能 / 前提），
    // 决策点照样记，`HumanApplied = false`。
    private static DecisionException? Classify(DecisionReplayHost.GcdAttempt attempt, string? reason)
    {
        var kind = DecisionExceptionKind.Rejected;
        var detail = reason ?? "world rejected the cast; no frame predicate explains it";
        if (attempt.PlayerDead
            || string.Equals(attempt.WindowAtLog, "dead", StringComparison.Ordinal))
        {
            kind = DecisionExceptionKind.Dead;
            detail = "the player was dead when the log cast happened";
        }
        else if (string.Equals(attempt.WindowAtLog, "action-locked", StringComparison.Ordinal)
                 || string.Equals(attempt.Window, "action-locked", StringComparison.Ordinal)
                 || (reason is not null && reason.Contains("锁行动", StringComparison.Ordinal)))
        {
            kind = DecisionExceptionKind.Stop;
            detail = reason ?? "the axis declares an action-locked (stop) window at the log cast";
        }
        else if (!attempt.HasTarget)
        {
            kind = DecisionExceptionKind.NoTarget;
            detail = "no current target at the submission frame";
        }
        else if (!attempt.TargetTargetable
                 || string.Equals(attempt.WindowAtLog, "untargetable", StringComparison.Ordinal)
                 || string.Equals(attempt.Window, "untargetable", StringComparison.Ordinal)
                 || (reason is not null && reason.Contains("不可选中", StringComparison.Ordinal)))
        {
            kind = DecisionExceptionKind.Untargetable;
            detail = string.Equals(attempt.WindowAtLog, "untargetable", StringComparison.Ordinal)
                ? "the axis declares an untargetable window at the log cast"
                : "the current target is not targetable at the submission frame";
        }
        else if (reason is not null && reason.Contains("黑名单", StringComparison.Ordinal))
        {
            kind = DecisionExceptionKind.Blacklisted;
        }
        else if (attempt.GcdRemainingAtFrame > 0 || attempt.AnimationLockAtFrame > 0)
        {
            kind = DecisionExceptionKind.GcdNotReady;
            detail = string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"the world was not ready for this cast (gcdRemaining={attempt.GcdRemainingAtFrame} ms, "
                + $"animationLock={attempt.AnimationLockAtFrame} ms): {reason ?? "no receipt"}");
        }
        else
        {
            // 帧可决策，只是人那一发在这个世界里不可执行（proc / 充能 / 前提）。
            return null;
        }

        return new DecisionException(
            kind,
            attempt.RecordedAtMs,
            attempt.ActionId,
            attempt.Window,
            attempt.AtMs,
            detail);
    }

    private static string WindowAt(FightSchedule schedule, long atMs) =>
        DecisionReplayHost.WindowName(schedule.WindowAt(atMs));

    private static int? Rank(IReadOnlyList<DecisionCandidate> candidates, uint actionId)
    {
        if (!BardActions.TryFindByCanonicalId(actionId, out var action))
            return null;
        for (var index = 0; index < candidates.Count; index++)
        {
            if (candidates[index].Action == action)
                return index + 1;
        }

        return null;
    }

    /// <summary>
    /// 日志 GCD 间隔的中位数（毫秒），只在 [1 500, 3 500] 里取样、少于 10 个样本返回 null。
    /// 与 B6 的 `FidelityFightRunner.MedianGcd` 同一口径：世界只有一份固定复唱，中位数是最不坏的近似。
    /// </summary>
    internal static long? MedianGcd(IReadOnlyList<FflogsReferenceSequence.ActionRow> actions)
    {
        var previous = long.MinValue;
        var intervals = new List<long>();
        foreach (var row in actions)
        {
            if (!string.Equals(row.Kind, "gcd", StringComparison.Ordinal))
                continue;
            if (previous != long.MinValue)
            {
                var interval = row.T - previous;
                if (interval is >= MinGcdIntervalMs and <= MaxGcdIntervalMs)
                    intervals.Add(interval);
            }

            previous = row.T;
        }

        if (intervals.Count < MinGcdIntervalSamples)
            return null;
        intervals.Sort();
        var middle = intervals.Count / 2;
        return intervals.Count % 2 == 1
            ? intervals[middle]
            : (intervals[middle - 1] + intervals[middle]) / 2;
    }

    // 与 `CeilingHarness` 同一条线性插值分位数（确定性，无浮点求和顺序问题）。
    private static long Percentile(long[] sorted, double fraction)
    {
        if (sorted.Length == 0)
            return 0;
        var position = fraction * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        if (lower == upper)
            return sorted[lower];
        return (long)Math.Round(sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower)));
    }
}
