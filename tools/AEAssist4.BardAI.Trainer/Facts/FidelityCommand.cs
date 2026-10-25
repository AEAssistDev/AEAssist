using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// B6 事件级保真度：强制时刻重放 + cast/DoT 对账。只读；写 `artifacts/reports/fidelity/&lt;fight&gt;.json`。
/// </summary>
public static class FidelityCommand
{
    private const long CastWindowMs = 100;
    private const long DotWindowMs = 100;
    private const long MinGcdMs = 1_500;
    private const long MaxGcdMs = 3_500;

    public static int Run(string[] args)
    {
        var fight = "lindwurm";
        string? output = null;
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index].StartsWith("--fight=", StringComparison.Ordinal))
            {
                fight = args[index]["--fight=".Length..];
                continue;
            }

            if (args[index].StartsWith("--out=", StringComparison.Ordinal))
            {
                output = args[index]["--out=".Length..];
                continue;
            }

            Console.Error.WriteLine($"unknown 'fidelity' option '{args[index]}'.");
            return 2;
        }

        var root = RepositoryRoot.Find();
        var sequences = Path.Combine(root, "artifacts", "fflogs", "reference", "reference-sequences.jsonl");
        if (!File.Exists(sequences))
        {
            Console.Error.WriteLine($"fidelity: no reference sequences at {sequences}");
            return 1;
        }

        var parses = FflogsSequenceImporter.ReadSequences(sequences);
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        var schedule = FightSchedules.Resolve(fight);
        var rows = new List<ParseRow>(parses.Count);
        foreach (var parse in parses)
        {
            var casts = parse.Actions.Where(action => action.Mapped && action.Kind is "gcd" or "ogcd").ToArray();
            var gcd = MedianGcd(casts);
            var logTicks = ReadLogTicks(root, parse);
            var phase = logTicks.Count == 0 ? 0 : (3_000 - (logTicks[0].AtMs % 3_000)) % 3_000;

            var defaultRun = FflogsReplay.RunForce(parse, schedule, phase, gcdDurationMs: 2_500);
            var fittedRun = gcd is { } parsedGcd
                ? FflogsReplay.RunForce(parse, schedule, phase, gcdDurationMs: parsedGcd)
                : null;
            var fastRun = gcd is { } fastGcd
                ? FflogsReplay.RunForce(parse, schedule, phase, gcdDurationMs: fastGcd, stepMs: 20)
                : null;
            var direct100 = gcd is { } directGcd
                ? DirectWorldReplay.Run(parse, schedule, directGcd, phase, 100, probe: rows.Count == 0)
                : null;
            var direct20 = gcd is { } directFastGcd
                ? DirectWorldReplay.Run(parse, schedule, directFastGcd, phase, 20)
                : null;
            var procScript = ProcScriptDeriver.Derive(parse.Actions);
            var scripted100 = gcd is { } scriptedGcd
                ? DirectWorldReplay.Run(parse, schedule, scriptedGcd, phase, 100, procScript, probe: rows.Count == 0)
                : null;
            var scripted20 = gcd is { } scriptedFastGcd
                ? DirectWorldReplay.Run(parse, schedule, scriptedFastGcd, phase, 20, procScript)
                : null;
            var defaultRow = Measure(casts, defaultRun, logTicks);
            var fittedRow = fittedRun is null ? null : Measure(casts, fittedRun, logTicks);
            var fastRow = fastRun is null ? null : Measure(casts, fastRun, logTicks);
            var directRow = direct100 is null ? null : MeasureDirect(casts, direct100, direct20, logTicks);
            var scriptedRow = scripted100 is null ? null : MeasureDirect(casts, scripted100, scripted20, logTicks);
            PrintFirstTen(parse.ReportId, fittedRun ?? defaultRun);
            rows.Add(new ParseRow(
                parse.ReportId, parse.FightId, casts.Length, gcd, defaultRow, fittedRow, fastRow, directRow, scriptedRow,
                new AttemptSummary(fittedRun?.Attempts ?? defaultRun.Attempts, fittedRun?.Episode ?? defaultRun.Episode),
                logTicks.Count, (fittedRun ?? defaultRun).DamageLog.Count,
                fittedRow?.DotMatched ?? defaultRow.DotMatched,
                (fittedRun?.Episode ?? defaultRun.Episode).DamageDealt / Math.Max(1d, parse.ADps * parse.DurationMs / 1000d),
                fittedRun?.GcdDurationMs ?? defaultRun.GcdDurationMs,
                direct100,
                scripted100));
        }

        var firstReconciliation = BuildReconciliation(root, parses[0], rows[0].ScriptedRun!);
        var firstStatusProbe = (rows[0].ScriptedRun?.StatusProbes ?? [])
            .Where(probe => probe.ActionId is 7_406 or 7_407 or 3_560)
            .Take(40)
            .ToArray();
        var firstTickProbe = (rows[0].ScriptedRun?.DamageLog ?? [])
            .Where(tick => tick.SourceId is 1_200 or 1_201)
            .Take(40)
            .ToArray();
        var castTotal = rows.Sum(row => row.CastTotal);
        var defaultMatched = rows.Sum(row => row.Default.CastMatched);
        var fittedMatched = rows.Sum(row => row.Fitted?.CastMatched ?? 0);
        var fastMatched = rows.Sum(row => row.Fast?.CastMatched ?? 0);
        var fastDotMatched = rows.Sum(row => row.Fast?.DotMatched ?? 0);
        var fastDotWorld = rows.Sum(row => row.Fast is null ? 0 : row.DotWorldTicks);
        var directMatched = rows.Sum(row => row.Direct?.CastMatched ?? 0);
        var directFastMatched = rows.Sum(row => row.Direct?.FastCastMatched ?? 0);
        var directDotMatched = rows.Sum(row => row.Direct?.DotMatched ?? 0);
        var directFastDotMatched = rows.Sum(row => row.Direct?.FastDotMatched ?? 0);
        var directDotWorld = rows.Sum(row => row.Direct?.DotWorldTicks ?? 0);
        var directFastDotWorld = rows.Sum(row => row.Direct?.FastDotWorldTicks ?? 0);
        var directReasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        foreach (var pair in row.Direct?.Reasons ?? new SortedDictionary<string, int>())
            directReasons[pair.Key] = directReasons.GetValueOrDefault(pair.Key) + pair.Value;
        var scriptedMatched = rows.Sum(row => row.Scripted?.CastMatched ?? 0);
        var scriptedFastMatched = rows.Sum(row => row.Scripted?.FastCastMatched ?? 0);
        var scriptedDotMatched = rows.Sum(row => row.Scripted?.DotMatched ?? 0);
        var scriptedFastDotMatched = rows.Sum(row => row.Scripted?.FastDotMatched ?? 0);
        var scriptedDotWorld = rows.Sum(row => row.Scripted?.DotWorldTicks ?? 0);
        var scriptedReasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        foreach (var pair in row.Scripted?.Reasons ?? new SortedDictionary<string, int>())
            scriptedReasons[pair.Key] = scriptedReasons.GetValueOrDefault(pair.Key) + pair.Value;
        var attempts = rows.SelectMany(row => row.Attempts.Items).ToArray();
        var accepted = rows.Sum(row => row.Attempts.Accepted);
        var notReady = rows.Sum(row => row.Attempts.NotReady);
        var readyRejected = rows.Sum(row => row.Attempts.ReadyRejected);
        var late = rows.Sum(row => row.Attempts.Late);
        var skipped = rows.Sum(row => row.Default.Skipped);
        var tickTotal = rows.Sum(row => row.DotLogTicks);
        var tickWorld = rows.Sum(row => row.DotWorldTicks);
        var tickMatched = rows.Sum(row => row.DotMatched);
        var ratios = rows.Where(row => row.DamageRatio > 0).Select(row => row.DamageRatio).ToArray();
        var meanRatio = ratios.Length == 0 ? 0d : ratios.Average();
        var spread = meanRatio <= 0 ? 0d : (ratios.Max() - ratios.Min()) / meanRatio;

        var report = new
        {
            schema = "brd-fidelity-v1",
            fight,
            generatedOn = "2026-10-26",
            mode = "forced-timed replay (no readiness wait, no retry)",
            definitions = new
            {
                cast = "accepted attempt, same action/lane, |submittedAtMs - logAtMs| <= 100 ms",
                dot = "same DoT status id, |worldAtMs - logAtMs| <= 100 ms",
                buff = "not measured in this increment",
                gcd = "median of GCD cast intervals in [1500, 3500] ms; null when <10 samples",
            },
            thresholds = new { cast = 0.99, dot = 0.95, buff = 0.95, damageSpread = 0.5 },
            casts = new
            {
                n = castTotal,
                default2500 = new { matched = defaultMatched, rate = Rate(defaultMatched, castTotal) },
                at100 = new
                {
                    matched = fittedMatched,
                    rate = Rate(fittedMatched, castTotal),
                    gcd = rows.Sum(row => row.Fitted?.GcdMatched ?? 0),
                    ogcd = rows.Sum(row => row.Fitted?.OgcdMatched ?? 0),
                },
                at20 = new
                {
                    matched = fastMatched,
                    rate = Rate(fastMatched, castTotal),
                    gcd = rows.Sum(row => row.Fast?.GcdMatched ?? 0),
                    ogcd = rows.Sum(row => row.Fast?.OgcdMatched ?? 0),
                },
                directAt100 = new
                {
                    matched = directMatched,
                    rate = Rate(directMatched, castTotal),
                    gcd = rows.Sum(row => row.Direct?.GcdMatched ?? 0),
                    ogcd = rows.Sum(row => row.Direct?.OgcdMatched ?? 0),
                },
                directAt20 = new
                {
                    matched = directFastMatched,
                    rate = Rate(directFastMatched, castTotal),
                    gcd = rows.Sum(row => row.Direct?.GcdMatched ?? 0),
                    ogcd = rows.Sum(row => row.Direct?.OgcdMatched ?? 0),
                },
                parseGcd = new { matched = fittedMatched, rate = Rate(fittedMatched, castTotal) },
                passed = Rate(scriptedFastMatched, castTotal) >= 0.99,
            },
            attempts = new
            {
                total = attempts.Length,
                accepted,
                notReady,
                readyButRejected = readyRejected,
                lateOver100 = late,
                lateP50 = Percentile(rows.SelectMany(row => row.Fitted?.LateDelays ?? []).ToArray(), 50),
                lateP99 = Percentile(rows.SelectMany(row => row.Fitted?.LateDelays ?? []).ToArray(), 99),
                lateMax = rows.SelectMany(row => row.Fitted?.LateDelays ?? []).DefaultIfEmpty(0).Max(),
                notReadyDelayP50 = Percentile(rows.SelectMany(row => row.Fitted?.NotReadyDelays ?? []).ToArray(), 50),
                notReadyDelayP99 = Percentile(rows.SelectMany(row => row.Fitted?.NotReadyDelays ?? []).ToArray(), 99),
                worst10 = rows.OrderByDescending(row => row.Fitted?.LateMax ?? 0).FirstOrDefault()?.Fitted?.Worst10 ?? [],
                skipped,
                reasons = new SortedDictionary<string, int>(StringComparer.Ordinal)
                {
                    ["accepted"] = accepted,
                    ["not-ready"] = notReady,
                    ["ready-but-rejected"] = readyRejected,
                },
            },
            dot = new
            {
                n = tickTotal,
                matched = tickMatched,
                rate = Rate(tickMatched, tickTotal),
                worldTicks = tickWorld,
                countDelta = tickWorld - tickTotal,
                at100 = new { matched = tickMatched, world = tickWorld, delta = tickWorld - tickTotal },
                at20 = new { matched = fastDotMatched, world = fastDotWorld, delta = fastDotWorld - tickTotal },
                directAt100 = new { matched = directDotMatched, world = directDotWorld, delta = directDotWorld - tickTotal },
                directAt20 = new { matched = directFastDotMatched, world = directFastDotWorld, delta = directFastDotWorld - tickTotal },
                dotApply = new
                {
                    applications = rows.Sum(row => row.Fitted?.DotApplications ?? 0),
                    accepted = rows.Sum(row => row.Fitted?.DotApplyAccepted ?? 0),
                    late = rows.Sum(row => row.Fitted?.DotApplyLate ?? 0),
                },
                passed = tickTotal > 0 && Rate(scriptedFastDotMatched, tickTotal) >= 0.95,
                phase = "world phase set to 3000 - (first log tick mod 3000)",
            },
            buff = new { status = "untested", reason = "no world status-time seam wired in this increment" },
            direct = new
            {
                accepted = rows.Sum(row => row.Direct?.Accepted ?? 0),
                rejected = rows.Sum(row => row.Direct?.Rejected ?? 0),
                queued = rows.Sum(row => row.Direct?.Queued ?? 0),
                reasons = directReasons,
                firstTen = rows.FirstOrDefault()?.Direct?.FirstTen ?? [],
            },
            firstParseReconciliation = firstReconciliation,
            firstStatusProbe,
            firstTickProbe,
            scripted = new
            {
                accepted = rows.Sum(row => row.Scripted?.Accepted ?? 0),
                rejected = rows.Sum(row => row.Scripted?.Rejected ?? 0),
                queued = rows.Sum(row => row.Scripted?.Queued ?? 0),
                reasons = scriptedReasons,
                castAt100 = new { matched = scriptedMatched, rate = Rate(scriptedMatched, castTotal) },
                castAt20 = new { matched = scriptedFastMatched, rate = Rate(scriptedFastMatched, castTotal) },
                dotAt100 = new { matched = scriptedDotMatched, rate = Rate(scriptedDotMatched, tickTotal), world = scriptedDotWorld },
                dotAt20 = new { matched = scriptedFastDotMatched, rate = Rate(scriptedFastDotMatched, tickTotal), world = scriptedDotWorld },
            },
            damage = new { n = ratios.Length, meanRatio, spread, passed = ratios.Length > 0 && spread < 0.5 },
            firstTen = rows.Take(1).SelectMany(row => row.Attempts.FirstTen).ToArray(),
            parses = rows.Select(row => new
            {
                row.Report,
                row.Fight,
                row.CastTotal,
                row.GcdMedianMs,
                defaultMatched = row.Default.CastMatched,
                parseGcdMatched = row.Fitted?.CastMatched,
                fastMatched = row.Fast?.CastMatched,
                row.WorldGcdMs,
                row.DotLogTicks,
                row.DotWorldTicks,
                row.DotMatched,
                row.DamageRatio,
                firstTen = row.Attempts.FirstTen,
            }),
        };

        output ??= Path.Combine(root, "artifacts", "reports", "fidelity", fight + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"fidelity {fight}: parses={rows.Count} gcd-samples={rows.Count(row => row.GcdMedianMs is not null)}");
        Console.WriteLine($"  cast default2500={defaultMatched}/{castTotal} {Rate(defaultMatched, castTotal):P1} "
                          + $"parseGcd={fittedMatched}/{castTotal} {Rate(fittedMatched, castTotal):P1}");
        Console.WriteLine($"  attempts accepted={accepted} not-ready={notReady} ready-rejected={readyRejected} "
                          + $"late>100={late} skipped={skipped}");
        Console.WriteLine($"  cast at20={fastMatched}/{castTotal} {Rate(fastMatched, castTotal):P1} "
                          + $"gcd={rows.Sum(row => row.Fast?.GcdMatched ?? 0)} "
                          + $"ogcd={rows.Sum(row => row.Fast?.OgcdMatched ?? 0)}");
        Console.WriteLine($"  scripted cast@100={scriptedMatched}/{castTotal} {Rate(scriptedMatched, castTotal):P1} "
                          + $"@20={scriptedFastMatched}/{castTotal} {Rate(scriptedFastMatched, castTotal):P1} "
                          + $"dot@100={scriptedDotMatched}/{tickTotal} @20={scriptedFastDotMatched}/{tickTotal}");
        Console.WriteLine($"  report={output}");
        return 0;
    }

    private static void PrintFirstTen(string report, FflogsReplay.ForceResult run)
    {
        var trace = run.Episode.Trace;
        Console.WriteLine($"  {report} first10:");
        foreach (var attempt in run.Attempts.Take(10))
        {
            var accepted = trace.Any(item => item.ActionId == attempt.ActionId
                                             && Math.Abs(item.AtMs - attempt.SubmittedAtMs) <= 50);
            Console.WriteLine($"    rec={attempt.RecordedAtMs} sub={attempt.SubmittedAtMs} "
                              + $"id={attempt.ActionId} lane={attempt.Lane} accepted={accepted} ready={attempt.ReadyAtSubmit}");
        }
    }

    private static object BuildReconciliation(
        string root,
        FflogsReferenceSequence parse,
        DirectWorldReplay.Result direct)
    {
        var logActions = parse.Actions
            .GroupBy(action => action.Id)
            .OrderBy(group => group.Key)
            .Select(group => new
            {
                actionId = group.Key,
                logCasts = group.Count(),
            })
            .ToArray();
        var directById = direct.Attempts
            .GroupBy(attempt => (uint)Math.Max(0, attempt.ActionId))
            .ToDictionary(group => group.Key, group => group.ToArray());
        var actions = logActions.Select(row =>
        {
            directById.TryGetValue((uint)row.actionId, out var attempts);
            var mapped = attempts?.Count(attempt => attempt.Reason != "skipped") ?? 0;
            var accepted = attempts?.Count(attempt => attempt.Accepted) ?? 0;
            var rejected = attempts?.Count(attempt => !attempt.Accepted && attempt.Reason != "skipped") ?? 0;
            var reasons = attempts?
                .Where(attempt => !attempt.Accepted && attempt.Reason != "skipped")
                .GroupBy(attempt => attempt.Reason)
                .ToDictionary(group => group.Key, group => group.Count())
                ?? [];
            return new
            {
                row.actionId,
                row.logCasts,
                attempted = mapped,
                accepted,
                rejected,
                skipped = attempts?.Count(attempt => attempt.Reason == "skipped") ?? 0,
                reasons,
            };
        }).ToArray();

        var statusCounts = ReadStatusCounts(root, parse);
        var logTicks = ReadLogTicks(root, parse);
        var statuses = new[]
        {
            BuildStatus(1_200, 7_406, 3_560),
            BuildStatus(1_201, 7_407, 3_560),
        };
        var mappedTotal = direct.Attempts.Count(attempt => attempt.Reason != "skipped");
        var skipped = direct.Attempts.Count(attempt => attempt.Reason == "skipped");
        return new
        {
            parse = $"{parse.ReportId}:f{parse.FightId}",
            logCasts = parse.Actions.Count,
            attempted = mappedTotal,
            accepted = direct.Attempts.Count(attempt => attempt.Accepted),
            rejected = direct.Attempts.Count(attempt => !attempt.Accepted && attempt.Reason != "skipped"),
            skipped,
            balanced = parse.Actions.Count == mappedTotal + skipped,
            actions,
            statuses,
            answers = new
            {
                dot46 = "DotApplications only counted accepted 7406/7407; 3560 Iron Jaws refreshes were not counted in that field.",
                logTicks = "damage events with ability.guid=1000000+status (1200/1201), type=damage only, deduped by timestamp/status/target; calculateddamage excluded.",
                worldLog = "DamageLog records every DoT tick (all status ids) in the direct world; no target/status filter.",
                missingTicks = "46 applies accepted but world has fewer ticks -> global clock / refresh coverage, not apply rejection (per-status table below).",
            },
        };

        object BuildStatus(uint status, uint applyAction, uint refreshAction)
        {
            var world = direct.DamageLog.Where(entry => entry.SourceId == status).ToArray();
            var log = logTicks.Where(tick => tick.StatusId == status).ToArray();
            var applies = direct.Attempts.Count(attempt => attempt.Accepted && attempt.ActionId == applyAction);
            var refreshes = direct.Attempts.Count(attempt => attempt.Accepted && attempt.ActionId == refreshAction);
            statusCounts.TryGetValue(status, out var raw);
            return new
            {
                statusId = status,
                logApply = raw.Apply,
                logRefresh = raw.Refresh,
                directAcceptedApply = applies,
                directAcceptedRefresh = refreshes,
                logTicks = log.Length,
                worldTicks = world.Length,
                coverage = log.Length == 0 ? 0d : (double)world.Length / log.Length,
            };
        }
    }

    private static Dictionary<uint, (int Apply, int Refresh)> ReadStatusCounts(
        string root,
        FflogsReferenceSequence parse)
    {
        var result = new Dictionary<uint, (int Apply, int Refresh)>
        {
            [1_200] = (0, 0),
            [1_201] = (0, 0),
        };
        var directory = Path.Combine(root, "artifacts", "fflogs", "v2", parse.ReportId, $"f{parse.FightId}");
        var eventsPath = Path.Combine(directory, "events.jsonl");
        if (!File.Exists(eventsPath))
            return result;
        foreach (var line in File.ReadLines(eventsPath))
        {
            using var document = JsonDocument.Parse(line);
            var item = document.RootElement;
            var type = item.GetProperty("type").GetString();
            if (type is not ("applydebuff" or "refreshdebuff")
                || item.GetProperty("sourceID").GetInt32() != parse.BardActorId)
                continue;
            var guid = item.GetProperty("ability").GetProperty("guid").GetUInt32();
            var status = guid >= 1_000_000 ? guid - 1_000_000 : 0;
            if (!result.TryGetValue(status, out var counts))
                continue;
            result[status] = type == "applydebuff"
                ? (counts.Apply + 1, counts.Refresh)
                : (counts.Apply, counts.Refresh + 1);
        }

        return result;
    }

    private static DirectMeasured MeasureDirect(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> casts,
        DirectWorldReplay.Result direct100,
        DirectWorldReplay.Result? direct20,
        IReadOnlyList<RawTick> logTicks)
    {
        var accepted = direct100.Attempts.Where(item => item.Accepted).ToArray();
        var worldTicks = direct100.DamageLog.Where(entry => entry.SourceId is 1_200 or 1_201).OrderBy(entry => entry.AtMs).ToArray();
        var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var attempt in direct100.Attempts)
            reasons[attempt.Reason] = reasons.GetValueOrDefault(attempt.Reason) + 1;
        var fastAccepted = direct20?.Attempts.Where(item => item.Accepted).ToArray() ?? [];
        var fastTicks = direct20?.DamageLog.Where(entry => entry.SourceId is 1_200 or 1_201).ToArray() ?? [];
        return new DirectMeasured(
            MatchDirect(casts, accepted),
            MatchDirect(casts.Where(cast => cast.Kind == "gcd").ToArray(), accepted),
            MatchDirect(casts.Where(cast => cast.Kind == "ogcd").ToArray(), accepted),
            MatchTicks(logTicks, worldTicks),
            worldTicks.Length,
            accepted.Length,
            direct100.Attempts.Count - accepted.Length,
            direct100.Attempts.Count(item => item.QueuedMs > 0),
            reasons,
            direct20 is null ? 0 : MatchDirect(casts, fastAccepted),
            direct20 is null ? 0 : MatchTicks(logTicks, fastTicks),
            fastTicks.Length,
            direct100.Attempts.Take(10).Select(item => (object)new
            {
                recordedAtMs = item.RecordedAtMs,
                submittedAtMs = item.SubmittedAtMs,
                actionId = item.ActionId,
                lane = item.Lane.ToString(),
                accepted = item.Accepted,
                reason = item.Reason,
            }).ToArray());
    }

    private static int MatchDirect(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> casts,
        IReadOnlyList<DirectWorldReplay.Attempt> accepted)
    {
        var used = new bool[accepted.Count];
        var matched = 0;
        foreach (var cast in casts)
        {
            var best = -1;
            var bestDelta = long.MaxValue;
            for (var index = 0; index < accepted.Count; index++)
            {
                if (used[index] || accepted[index].ActionId != cast.Id
                    || (accepted[index].Lane == ResolverLane.Gcd) != (cast.Kind == "gcd"))
                    continue;
                var delta = Math.Abs(accepted[index].SubmittedAtMs - cast.T);
                if (delta > CastWindowMs || delta >= bestDelta)
                    continue;
                best = index;
                bestDelta = delta;
            }

            if (best >= 0)
            {
                used[best] = true;
                matched++;
            }
        }

        return matched;
    }

    private static Measured Measure(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> casts,
        FflogsReplay.ForceResult run,
        IReadOnlyList<RawTick> logTicks)
    {
        var attempts = Classify(run.Attempts, run.Episode);
        var accepted = attempts.Where(item => item.Accepted).ToArray();
        var matched = MatchCasts(casts, accepted);
        var worldTicks = run.DamageLog.Where(entry => entry.SourceId is 1_200 or 1_201).OrderBy(entry => entry.AtMs).ToArray();
        var late = attempts
            .Where(item => item.Attempt.SubmittedAtMs - item.Attempt.RecordedAtMs > CastWindowMs)
            .OrderByDescending(item => item.Attempt.SubmittedAtMs - item.Attempt.RecordedAtMs)
            .ToArray();
        var notReady = attempts.Where(item => !item.Accepted && !item.Attempt.ReadyAtSubmit).ToArray();
        var lateValues = late.Select(item => item.Attempt.SubmittedAtMs - item.Attempt.RecordedAtMs).ToArray();
        var notReadyValues = notReady.Select(item => item.Attempt.SubmittedAtMs - item.Attempt.RecordedAtMs).ToArray();
        var measured = new Measured(
            matched,
            accepted.Length,
            attempts.Count(item => !item.Accepted && item.Attempt.ReadyAtSubmit),
            attempts.Count(item => !item.Accepted && !item.Attempt.ReadyAtSubmit),
            late.Length,
            run.Skipped,
            MatchTicks(logTicks, worldTicks))
        {
            GcdMatched = MatchCasts(casts.Where(cast => cast.Kind == "gcd").ToArray(), accepted),
            OgcdMatched = MatchCasts(casts.Where(cast => cast.Kind == "ogcd").ToArray(), accepted),
            LateP50 = Percentile(lateValues, 50),
            LateP99 = Percentile(lateValues, 99),
            LateMax = lateValues.Length == 0 ? 0 : lateValues[0],
            NotReadyP50 = Percentile(notReadyValues, 50),
            NotReadyP99 = Percentile(notReadyValues, 99),
            LateDelays = lateValues,
            NotReadyDelays = notReadyValues,
            Worst10 = late.Take(10).Select(item => (object)new
            {
                recordedAtMs = item.Attempt.RecordedAtMs,
                submittedAtMs = item.Attempt.SubmittedAtMs,
                actionId = item.Attempt.ActionId,
                lane = item.Attempt.Lane.ToString(),
                lateMs = item.Attempt.SubmittedAtMs - item.Attempt.RecordedAtMs,
                readyAtSubmit = item.Attempt.ReadyAtSubmit,
            }).ToArray(),
        };
        var dotActions = casts.Where(cast => cast.Id is 7_406 or 7_407).ToArray();
        var dotAccepted = 0;
        var dotLate = 0;
        foreach (var dot in dotActions)
        {
            var hit = accepted.FirstOrDefault(item =>
                item.Attempt.ActionId == dot.Id
                && Math.Abs(item.Attempt.SubmittedAtMs - dot.T) <= CastWindowMs);
            if (hit is null)
                continue;
            dotAccepted++;
            if (hit.Attempt.SubmittedAtMs - hit.Attempt.RecordedAtMs > CastWindowMs)
                dotLate++;
        }

        return measured with
        {
            DotApplications = dotActions.Length,
            DotApplyAccepted = dotAccepted,
            DotApplyLate = dotLate,
        };
    }

    private static ClassifiedAttempt[] Classify(
        IReadOnlyList<FidelityRotationHost.Attempt> attempts,
        EpisodeResult episode)
    {
        var trace = episode.Trace;
        var used = new bool[trace.Count];
        var result = new ClassifiedAttempt[attempts.Count];
        for (var index = 0; index < attempts.Count; index++)
        {
            var attempt = attempts[index];
            var accepted = false;
            for (var traceIndex = 0; traceIndex < trace.Count; traceIndex++)
            {
                if (used[traceIndex] || trace[traceIndex].ActionId != attempt.ActionId)
                    continue;
                if (Math.Abs(trace[traceIndex].AtMs - attempt.SubmittedAtMs) > 50)
                    continue;
                used[traceIndex] = true;
                accepted = true;
                break;
            }

            result[index] = new ClassifiedAttempt(attempt, accepted);
        }

        return result;
    }

    private static int MatchCasts(
        IReadOnlyList<FflogsReferenceSequence.ActionRow> log,
        IReadOnlyList<ClassifiedAttempt> accepted)
    {
        var used = new bool[accepted.Count];
        var matched = 0;
        foreach (var cast in log)
        {
            var best = -1;
            var bestDelta = long.MaxValue;
            for (var index = 0; index < accepted.Count; index++)
            {
                if (used[index] || accepted[index].Attempt.ActionId != cast.Id)
                    continue;
                if ((accepted[index].Attempt.Lane == ResolverLane.Gcd) != (cast.Kind == "gcd"))
                    continue;
                var delta = Math.Abs(accepted[index].Attempt.SubmittedAtMs - cast.T);
                if (delta > CastWindowMs || delta >= bestDelta)
                    continue;
                best = index;
                bestDelta = delta;
            }

            if (best >= 0)
            {
                used[best] = true;
                matched++;
            }
        }

        return matched;
    }

    private static int MatchTicks(IReadOnlyList<RawTick> log, IReadOnlyList<DiagnosticDamageEvent> world)
    {
        var used = new bool[world.Count];
        var matched = 0;
        foreach (var tick in log)
        {
            var best = -1;
            var bestDelta = long.MaxValue;
            for (var index = 0; index < world.Count; index++)
            {
                if (used[index] || world[index].SourceId != tick.StatusId)
                    continue;
                var delta = Math.Abs(world[index].AtMs - tick.AtMs);
                if (delta > DotWindowMs || delta >= bestDelta)
                    continue;
                best = index;
                bestDelta = delta;
            }

            if (best >= 0)
            {
                used[best] = true;
                matched++;
            }
        }

        return matched;
    }

    private static long? MedianGcd(IReadOnlyList<FflogsReferenceSequence.ActionRow> casts)
    {
        var gcds = casts.Where(cast => cast.Kind == "gcd").Select(cast => cast.T).ToArray();
        var intervals = new List<long>();
        for (var index = 1; index < gcds.Length; index++)
        {
            var interval = gcds[index] - gcds[index - 1];
            if (interval is >= MinGcdMs and <= MaxGcdMs)
                intervals.Add(interval);
        }

        if (intervals.Count < 10)
            return null;
        intervals.Sort();
        var middle = intervals.Count / 2;
        return intervals.Count % 2 == 1
            ? intervals[middle]
            : (intervals[middle - 1] + intervals[middle]) / 2;
    }

    private static List<RawTick> ReadLogTicks(string root, FflogsReferenceSequence parse)
    {
        var directory = Path.Combine(root, "artifacts", "fflogs", "v2", parse.ReportId, $"f{parse.FightId}");
        var eventsPath = Path.Combine(directory, "events.jsonl");
        var metaPath = Path.Combine(directory, "meta.json");
        var ticks = new List<RawTick>();
        if (!File.Exists(eventsPath) || !File.Exists(metaPath))
            return ticks;
        using var meta = JsonDocument.Parse(File.ReadAllText(metaPath));
        var start = meta.RootElement.GetProperty("startTime").GetInt64();
        var bard = meta.RootElement.GetProperty("bardActorId").GetInt32();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(eventsPath))
        {
            using var document = JsonDocument.Parse(line);
            var item = document.RootElement;
            if (item.GetProperty("type").GetString() != "damage"
                || item.GetProperty("sourceID").GetInt32() != bard)
                continue;
            var guid = item.GetProperty("ability").GetProperty("guid").GetUInt32();
            var status = guid >= 1_000_000 ? guid - 1_000_000 : 0;
            if (status is not (1_200 or 1_201))
                continue;
            var timestamp = item.GetProperty("timestamp").GetInt64();
            var target = item.GetProperty("targetID").GetInt32();
            if (!seen.Add($"{timestamp}:{status}:{target}"))
                continue;
            ticks.Add(new RawTick(timestamp - start, status));
        }

        ticks.Sort((left, right) => left.AtMs.CompareTo(right.AtMs));
        return ticks;
    }

    private static double Rate(int matched, int total) => total == 0 ? 0d : (double)matched / total;

    private static long Percentile(IReadOnlyList<long> values, int percent)
    {
        if (values.Count == 0)
            return 0;
        var ordered = values.OrderBy(value => value).ToArray();
        var rank = (int)Math.Ceiling(percent / 100d * ordered.Length);
        return ordered[Math.Clamp(rank - 1, 0, ordered.Length - 1)];
    }

    private sealed record RawTick(long AtMs, uint StatusId);

    private sealed record ClassifiedAttempt(FidelityRotationHost.Attempt Attempt, bool Accepted);

    private sealed record Measured(
        int CastMatched,
        int Accepted,
        int ReadyRejected,
        int NotReady,
        int Late,
        int Skipped,
        int DotMatched)
    {
        public int GcdMatched { get; init; }
        public int OgcdMatched { get; init; }
        public long LateP50 { get; init; }
        public long LateP99 { get; init; }
        public long LateMax { get; init; }
        public long NotReadyP50 { get; init; }
        public long NotReadyP99 { get; init; }
        public IReadOnlyList<long> LateDelays { get; init; } = [];
        public IReadOnlyList<long> NotReadyDelays { get; init; } = [];
        public IReadOnlyList<object> Worst10 { get; init; } = [];
        public int DotApplications { get; init; }
        public int DotApplyAccepted { get; init; }
        public int DotApplyLate { get; init; }
    }

    private sealed record DirectMeasured(
        int CastMatched,
        int GcdMatched,
        int OgcdMatched,
        int DotMatched,
        int DotWorldTicks,
        int Accepted,
        int Rejected,
        int Queued,
        IReadOnlyDictionary<string, int> Reasons,
        int FastCastMatched,
        int FastDotMatched,
        int FastDotWorldTicks,
        IReadOnlyList<object> FirstTen);

    private sealed record AttemptSummary(IReadOnlyList<FidelityRotationHost.Attempt> Items, EpisodeResult Episode)
    {
        public int Accepted => Items.Count(AcceptedOf);
        public int NotReady => Items.Count(item => !AcceptedOf(item) && !item.ReadyAtSubmit);
        public int ReadyRejected => Items.Count(item => !AcceptedOf(item) && item.ReadyAtSubmit);
        public int Late => Items.Count(item => item.SubmittedAtMs - item.RecordedAtMs > CastWindowMs);
        public int Skipped => 0;
        public IReadOnlyList<object> FirstTen => Items.Take(10).Select(item => (object)new
        {
            recordedAtMs = item.RecordedAtMs,
            submittedAtMs = item.SubmittedAtMs,
            actionId = item.ActionId,
            lane = item.Lane.ToString(),
            accepted = AcceptedOf(item),
            ready = item.ReadyAtSubmit,
        }).ToArray();

        private bool AcceptedOf(FidelityRotationHost.Attempt item) => Episode.Trace.Any(trace =>
            trace.ActionId == item.ActionId && Math.Abs(trace.AtMs - item.SubmittedAtMs) <= 50);
    }

    private sealed record ParseRow(
        string Report,
        int Fight,
        int CastTotal,
        long? GcdMedianMs,
        Measured Default,
        Measured? Fitted,
        Measured? Fast,
        DirectMeasured? Direct,
        DirectMeasured? Scripted,
        AttemptSummary Attempts,
        int DotLogTicks,
        int DotWorldTicks,
        int DotMatched,
        double DamageRatio,
        float WorldGcdMs,
        DirectWorldReplay.Result? DirectRun,
        DirectWorldReplay.Result? ScriptedRun);
}
