using System.Text;
using System.Text.Json.Nodes;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `brd-decisions-v1` 的唯一渲染点：JSONL 一行一个决策点、`summary.json` 一份汇总。**固定键序**、
/// 不读时钟、不排序（调用方给的顺序就是 rank / 帧顺序，天然确定），同一个输入两跑逐字节相同。
///
/// 口径（与 `docs/contracts/brd-decisions-v1.md` 逐条对应）：
/// <list type="bullet">
/// <item>`t` 是**决策帧**（回放世界里 GCD 车道被问的那一帧），`logT` 是日志里那发 GCD 的记录时刻；
///       `t − logT` 就是重放滞后（世界 GCD 没在日志时刻转好时为正）。</item>
/// <item>`cands` 是策略自己的 ready GCD 候选面（分数降序 / 动作序号升序），`chosen` 是它这一帧会交的
///       那一发（null = hold），`argmax` 是候选第一名（hold 时也有）。</item>
/// <item>`human` 是日志那一发映射到的 catalog 动作；`humanRank` 是它在 `cands` 里的名次（不在 = null）。</item>
/// </list>
/// </summary>
internal static class DecisionJson
{
    /// <summary>数据集 schema（JSONL 每行与 summary 同值）。</summary>
    internal const string Schema = "brd-decisions-v1";

    /// <summary>候选面里分数的保留位数（与 `eval ceiling` 的报告精度同档）。</summary>
    private const int ScoreDecimals = 3;

    /// <summary>倍率类读数的保留位数。</summary>
    private const int MultiplierDecimals = 6;

    /// <summary>一个副本的 JSONL 全文（每行一个决策点，末尾换行）。</summary>
    internal static string WriteDataset(FightDecisionReading fight)
    {
        var builder = new StringBuilder(1 << 20);
        foreach (var parse in fight.Parses)
        {
            foreach (var point in parse.Points)
            {
                builder.Append(DecisionLine(fight, point).ToJsonString()).Append('\n');
            }
        }

        return builder.ToString();
    }

    /// <summary>一个决策点的一行 JSON（固定键序）。</summary>
    internal static JsonObject DecisionLine(FightDecisionReading fight, DecisionPoint point)
    {
        var parse = fight.Parses[point.Parse];
        var line = new JsonObject
        {
            ["schema"] = Schema,
            ["set"] = fight.Set,
            ["fight"] = fight.Fight,
            ["p"] = point.Parse,
            ["rank"] = parse.Parse.Rank,
            ["report"] = parse.Parse.ReportId,
            ["fid"] = parse.Parse.FightId,
            ["i"] = point.Index,
            ["t"] = point.AtMs,
            ["logT"] = point.LogAtMs,
            ["lagMs"] = point.AtMs - point.LogAtMs,
            ["window"] = point.Window,
            ["state"] = StateJson(point.Probe.State),
            ["cands"] = CandidatesJson(point.Probe.Candidates),
            ["chosen"] = point.Probe.Chosen is { } chosen ? ActionName(chosen) : null,
            ["chosenScore"] = Round(point.Probe.ChosenScore, ScoreDecimals),
            ["argmax"] = point.Probe.Argmax is { } argmax ? ActionName(argmax) : null,
            ["argmaxScore"] = Round(point.Probe.ArgmaxScore, ScoreDecimals),
            ["human"] = ActionName(point.Human),
            ["humanId"] = point.HumanActionId,
            ["humanRank"] = point.HumanRank,
            ["humanInCands"] = point.HumanInCandidates,
            ["humanApplied"] = point.HumanApplied,
            ["humanRejection"] = point.HumanRejection,
            ["agree"] = point.Probe.Chosen == point.Human,
        };
        return line;
    }

    private static JsonArray CandidatesJson(IReadOnlyList<DecisionCandidate> candidates)
    {
        var array = new JsonArray();
        for (var index = 0; index < candidates.Count; index++)
        {
            array.Add(new JsonObject
            {
                ["a"] = ActionName(candidates[index].Action),
                ["s"] = Round(candidates[index].Score, ScoreDecimals),
            });
        }

        return array;
    }

    /// <summary>策略看到的那一帧状态（固定键序）。</summary>
    internal static JsonObject StateJson(in BardState state)
    {
        var json = new JsonObject
        {
            ["elapsed"] = state.ElapsedMs,
            ["timelineElapsed"] = state.TimelineElapsedMs,
            ["song"] = SongName(state.Song),
            ["songRemaining"] = state.SongRemainingMs,
            ["repertoire"] = state.Repertoire,
            ["soulVoice"] = state.SoulVoice,
            ["coda"] = state.CodaCount,
            ["caustic"] = state.CausticRemainingMs,
            ["storm"] = state.StormRemainingMs,
            ["raging"] = state.RagingRemainingMs,
            ["battleVoice"] = state.BattleVoiceRemainingMs,
            ["radiantFinale"] = state.RadiantFinaleRemainingMs,
            ["radiantStacks"] = state.RadiantFinaleStacks,
            ["hawksEye"] = state.HasHawksEye,
            ["barrage"] = state.HasBarrage,
            ["blast"] = state.HasBlastReady,
            ["resonant"] = state.HasResonantReady,
            ["encore"] = state.HasEncoreReady,
            ["encoreStacks"] = state.EncoreStacks,
            ["hostileCount"] = state.HostileCount,
            ["threat"] = Round(state.Threat, ScoreDecimals),
            ["playerHp"] = state.PlayerHpPercent,
            ["partyMinHp"] = state.PartyMinHpPercent,
            ["gcdRemaining"] = state.GcdRemainingMs,
            ["weaveCapacity"] = state.RemainingWeaveCapacity,
            ["inCombat"] = state.InCombat,
            ["partyBuff"] = state.PartyBuffActive,
            ["nextPartyBuff"] = state.NextPartyBuffMs,
            ["causticSnapshot"] = Round(state.CausticSnapshotMultiplier, MultiplierDecimals),
            ["stormSnapshot"] = Round(state.StormSnapshotMultiplier, MultiplierDecimals),
            ["potion"] = state.HasPotionBuff,
            ["dead"] = state.IsDead,
            ["focusCount"] = state.FocusTargetCount,
            ["target"] = TargetJson(state.CurrentTarget),
        };
        return json;
    }

    private static JsonObject TargetJson(in BardTarget target) => new()
    {
        ["id"] = target.Id,
        ["objectId"] = target.ObjectId,
        ["dataId"] = target.DataId,
        ["role"] = target.Role.ToString().ToLowerInvariant(),
        ["valid"] = target.IsValid,
        ["present"] = target.IsPresent,
        ["targetable"] = target.IsTargetable,
        ["attackable"] = target.IsAttackable,
        ["blacklisted"] = target.IsDotBlacklisted,
        ["hpPercent"] = target.HpPercent,
        ["lifeMs"] = target.EstimatedRemainingLifeMs,
        ["targetableRemaining"] = target.TargetableRemainingMs,
        ["caustic"] = target.CausticRemainingMs,
        ["storm"] = target.StormRemainingMs,
        ["distance"] = target.DistanceYalms is { } distance ? Round(distance, ScoreDecimals) : null,
    };

    /// <summary>catalog 动作名（`BardActions.Of(...).Key.Value`，跨语言稳定）。</summary>
    internal static string ActionName(BardAction action) => BardActions.Of(action).Key.Value;

    private static string SongName(BardSong song) => song switch
    {
        BardSong.None => "none",
        BardSong.MagesBallad => "mages-ballad",
        BardSong.ArmysPaeon => "armys-paeon",
        BardSong.WanderersMinuet => "wanderers-minuet",
        _ => song.ToString().ToLowerInvariant(),
    };

    private static double Round(double value, int decimals) => Math.Round(value, decimals, MidpointRounding.AwayFromZero);

    private static long Median(IEnumerable<long> values)
    {
        var sorted = values.ToArray();
        if (sorted.Length == 0)
            return 0;
        Array.Sort(sorted);
        return sorted[sorted.Length / 2];
    }

    // ── summary.json ───────────────────────────────────────────────────────────

    /// <summary>`summary.json` 的全文（`brd-decisions-v1`）：逐副本 / 逐 parse 的计数、例外、滞后与一致率。</summary>
    internal static JsonObject BuildSummary(
        string generatedOn,
        string commandLine,
        int stepMs,
        int evaluationsPerStep,
        int candidateCap,
        string policyDescription,
        IReadOnlyList<FightDecisionReading> fights,
        StrataReport strata,
        IReadOnlyList<RegretReport> regrets)
    {
        var parses = new JsonArray();
        foreach (var fight in fights)
        {
            foreach (var parse in fight.Parses)
                parses.Add(ParseJson(fight, parse));
        }

        var fightRows = new JsonArray();
        foreach (var fight in fights)
            fightRows.Add(FightJson(fight));

        return new JsonObject
        {
            ["schema"] = Schema,
            ["generatedOn"] = generatedOn,
            ["command"] = commandLine,
            ["policy"] = policyDescription,
            ["stepMs"] = stepMs,
            ["evaluationsPerStep"] = evaluationsPerStep,
            ["candidateCap"] = candidateCap,
            ["definitions"] = new JsonObject
            {
                ["decisionPoint"] =
                    "a replay frame at which the GCD lane was asked and the log's GCD cast was attempted while the "
                    + "frame was decidable: world GCD truly ready, no animation lock, player alive, a present and "
                    + "targetable target, no stop window. A frame whose human action the world refused for an "
                    + "action-level reason (proc/charges/precondition) is still a decision point, flagged "
                    + "humanApplied=false with the world's receipt.",
                ["decisionFrame"] = "t = CombatFrameHeader.SampledAtMs of that frame; logT = the log cast's time",
                ["decidableGcdCycle"] =
                    "one mapped, world-executable GCD cast in the reference sequence whose replay frame was "
                    + "decidable; every such cast is exactly one decision point or one non-decidable exception "
                    + "(partition). Decision points where the world refused the human's action still count.",
                ["exceptionClasses"] =
                    "no-target / untargetable / dead / stop are the four plan classes (classified from the frame, "
                    + "the boss axis and the world's submission receipt); gcd-not-ready (the world still not ready "
                    + "at the frame) / unmapped (action outside the world table) / unsubmitted (beyond the replay "
                    + "horizon) / blacklisted (DoT blacklist on the target) are reported separately and never folded "
                    + "into the four",
                ["state"] =
                    "the policy's own BardState on that frame (the same second observation layer eval kpi uses: "
                    + "BardObservation.Refresh + the policy's DoT snapshot multipliers)",
                ["candidates"] =
                    "the policy's own ready GCD surface (BardPolicy.CopyGcdCandidates), sorted score-desc / "
                    + "action-index-asc, capped at candidateCap - the same surface eval ceiling uses",
                ["chosen"] = "the action the policy would submit at that frame (null = it would hold)",
                ["argmax"] = "the policy's top candidate (equal to chosen unless the policy holds)",
                ["humanApplied"] =
                    "true when the world accepted the human's cast at that frame; false = the frame was decidable "
                    + "but the specific action was not executable in this replay (proc/charges/precondition), with "
                    + "the world's receipt in humanRejection",
                ["agreement"] =
                    "chosen == human over the decision points where the world accepted the human's cast "
                    + "(humanApplied); NOT an objective (the LCS lesson)",
                ["lag"] =
                    "t - logT. One frame (100 ms) is normal: the log cast is replayed at the next 100 ms frame. A "
                    + "larger lag means the world's single median recast (gcdDurationMs) could not host this log's "
                    + "cadence at that moment (accelerated GCD segments such as Army's Paeon), so the recorded state "
                    + "is the emission frame's state and may already include the human's later oGCD effects. "
                    + "Filter on lagMs for state-sensitive uses; counts above 100 ms and 500 ms are reported.",
                ["policyRuns"] =
                    "the policy is the production BardPolicy with the same genome and axis timeline, invoked on "
                    + "the replay's frames exactly as production would (GCD and oGCD lanes), with no opener plan: "
                    + "the opener is a plan, not a policy candidate",
            },
            ["summary"] = SummaryJson(fights),
            ["agreementStrata"] = StrataJson(strata),
            ["regret"] = RegretJson(regrets),
            ["fights"] = fightRows,
            ["parses"] = parses,
        };
    }

    // ── 分层一致率（D2） ─────────────────────────────────────────────────────────

    private static JsonObject StrataJson(StrataReport strata) => new()
    {
        ["burst"] = DimensionJson(strata.Burst),
        ["targets"] = DimensionJson(strata.Targets),
        ["stopWindow"] = DimensionJson(strata.StopWindow),
        ["death"] = DimensionJson(strata.Death),
        ["declaredBurstWindow"] = DimensionJson(strata.DeclaredBurst),
    };

    private static JsonObject DimensionJson(IReadOnlyList<StratumReading> rows)
    {
        var buckets = new JsonArray();
        var definition = string.Empty;
        foreach (var row in rows)
        {
            definition = row.Definition;
            buckets.Add(new JsonObject
            {
                ["bucket"] = row.Bucket,
                ["n"] = row.N,
                ["matches"] = row.Matches,
                ["agreement"] = row.N == 0 ? null : Round(row.Agreement, 6),
                ["measured"] = row.Measured,
            });
        }

        return new JsonObject
        {
            ["definition"] = definition,
            ["buckets"] = buckets,
        };
    }

    // ── 后悔分桶（D2） ───────────────────────────────────────────────────────────

    private static JsonObject RegretJson(IReadOnlyList<RegretReport> regrets)
    {
        var fights = new JsonArray();
        var ourTotals = new SortedDictionary<string, (int N, double Sum, int Positive)>(StringComparer.Ordinal);
        var allDecisions = new JsonArray();
        foreach (var report in regrets)
        {
            var buckets = new JsonObject
            {
                ["byOurAction"] = BucketsJson(report.Buckets("ours", byClass: false)),
                ["byHumanAction"] = BucketsJson(report.Buckets("human", byClass: false)),
                ["byOurClass"] = BucketsJson(report.Buckets("ours", byClass: true)),
                ["byHumanClass"] = BucketsJson(report.Buckets("human", byClass: true)),
            };
            foreach (var bucket in report.Buckets("ours", byClass: false))
            {
                var current = ourTotals.GetValueOrDefault(bucket.Key);
                ourTotals[bucket.Key] = (
                    current.N + bucket.N, current.Sum + bucket.SumRegret, current.Positive + bucket.Positive);
            }

            foreach (var decision in report.Decisions)
            {
                allDecisions.Add(new JsonObject
                {
                    ["fight"] = report.Fight,
                    ["p"] = decision.Parse,
                    ["i"] = decision.Index,
                    ["t"] = decision.AtMs,
                    ["logT"] = decision.LogAtMs,
                    ["ours"] = decision.Ours,
                    ["human"] = decision.Human,
                    ["ourClass"] = decision.OurClass,
                    ["humanClass"] = decision.HumanClass,
                    ["qOurs"] = Round(decision.OurQ, 3),
                    ["qHuman"] = Round(decision.HumanQ, 3),
                    ["regret"] = Round(decision.Regret, 3),
                    ["relative"] = decision.Relative is { } relative ? Round(relative, 6) : null,
                });
            }

            fights.Add(new JsonObject
            {
                ["fight"] = report.Fight,
                ["perParse"] = report.PerParse,
                ["candidates"] = report.Candidates,
                ["selected"] = report.Selected,
                ["evaluated"] = report.Evaluated,
                ["notEvaluable"] = report.NotEvaluableCount,
                ["sumRegret"] = Round(report.SumRegret, 3),
                ["meanRegret"] = report.Decisions.Count == 0
                    ? null
                    : Round(report.SumRegret / report.Decisions.Count, 3),
                ["buckets"] = buckets,
            });
        }

        var top = new JsonArray();
        foreach (var pair in ourTotals)
        {
            top.Add(new JsonObject
            {
                ["skill"] = pair.Key,
                ["n"] = pair.Value.N,
                ["sumRegret"] = Round(pair.Value.Sum, 3),
                ["meanRegret"] = pair.Value.N == 0 ? null : Round(pair.Value.Sum / pair.Value.N, 3),
                ["positive"] = pair.Value.Positive,
            });
        }

        var ordered = new List<JsonObject>(top.Count);
        foreach (var node in top)
            ordered.Add((JsonObject)node!);
        ordered.Sort(static (left, right) =>
        {
            var bySum = ((double)right["sumRegret"]!).CompareTo((double)left["sumRegret"]!);
            return bySum != 0 ? bySum : string.CompareOrdinal((string)left["skill"]!, (string)right["skill"]!);
        });
        var topThree = new JsonArray();
        foreach (var node in ordered.Take(3))
            topThree.Add(node.DeepClone());

        return new JsonObject
        {
            ["objective"] = "Q = ExpectedDamage + PartyBuffDamage of the continuation (same objective as eval ceiling)",
            ["method"] =
                "Q(human) and Q(ours) each re-run the episode: the human prefix is replayed up to the decision "
                + "frame, then the production policy drives to fight end with the first GCD forced to the action "
                + "under evaluation (ForcedDecisionPlan). regret = Q(human) - Q(ours); positive means our choice "
                + "was worse. Both continuations share the same prefix, genome and axis.",
            ["sampling"] =
                "per parse, equidistant over the eligible mismatched decisions (--regret=N). Eligible = the world "
                + "accepted the human's cast, the human's action is in the policy's candidate surface, and "
                + $"lagMs <= {DecisionRegret.MaxLagMs}",
            ["excluded"] = new JsonObject
            {
                ["notApplied"] = regrets.Sum(static report => report.NotAppliedMismatches),
                ["notInCandidates"] = regrets.Sum(static report => report.NotInCandidatesMismatches),
                ["tooLate"] = regrets.Sum(static report => report.TooLateMismatches),
            },
            ["notEvaluable"] = new JsonObject
            {
                ["n"] = regrets.Sum(static report => report.NotEvaluableCount),
                ["reasons"] = ReasonsJson(regrets),
            },
            ["topSkills"] = topThree,
            ["fights"] = fights,
            ["decisions"] = allDecisions,
        };
    }

    private static JsonArray ReasonsJson(IReadOnlyList<RegretReport> regrets)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var report in regrets)
        {
            foreach (var reason in report.NotEvaluableReasons)
                counts[reason] = counts.GetValueOrDefault(reason) + 1;
        }

        var array = new JsonArray();
        foreach (var pair in counts)
            array.Add(new JsonObject { ["reason"] = pair.Key, ["n"] = pair.Value });
        return array;
    }

    private static JsonArray BucketsJson(IReadOnlyList<RegretBucket> buckets)
    {
        var array = new JsonArray();
        foreach (var bucket in buckets)
        {
            array.Add(new JsonObject
            {
                ["key"] = bucket.Key,
                ["n"] = bucket.N,
                ["sumRegret"] = Round(bucket.SumRegret, 3),
                ["meanRegret"] = bucket.N == 0 ? null : Round(bucket.Mean, 3),
                ["positive"] = bucket.Positive,
            });
        }

        return array;
    }

    private static JsonObject SummaryJson(IReadOnlyList<FightDecisionReading> fights)
    {
        var exceptions = new JsonObject();
        foreach (var kind in Enum.GetValues<DecisionExceptionKind>())
        {
            if (kind == DecisionExceptionKind.Decidable)
                continue;
            var count = fights.Sum(fight => fight.ExceptionCounts()[kind]);
            exceptions[ExceptionName(kind)] = count;
        }

        var decisions = fights.Sum(static fight => fight.Decisions);
        var applied = fights.Sum(static fight => fight.AppliedDecisions);
        var matches = fights.Sum(static fight => fight.Matches);
        var lagBeyond = fights.Sum(static fight => fight.Parses.Sum(static parse => parse.LagBeyondFrame));
        var lagHalf = fights.Sum(static fight => fight.Parses.Sum(static parse => parse.LagBeyondHalfSecond));
        var partitionsOk = fights.All(static fight => fight.PartitionOk);
        var worldAgrees = fights.All(static fight => fight.WorldAgrees);
        return new JsonObject
        {
            ["parses"] = fights.Sum(static fight => fight.Parses.Count),
            ["decisions"] = decisions,
            ["appliedDecisions"] = applied,
            ["unappliedDecisions"] = decisions - applied,
            ["executableGcdCasts"] = fights.Sum(static fight => fight.ExecutableGcdCasts),
            ["logGcdCasts"] = fights.Sum(static fight => fight.LogGcdCasts),
            ["worldAcceptedGcds"] = fights.Sum(static fight => fight.WorldAcceptedGcds),
            ["exceptions"] = exceptions,
            ["partitionOk"] = partitionsOk,
            ["worldAgrees"] = worldAgrees,
            ["agreement"] = applied == 0 ? 0d : (double)matches / applied,
            ["matches"] = matches,
            ["lagBeyondOneFrame"] = lagBeyond,
            ["lagBeyondHalfSecond"] = lagHalf,
            ["fights"] = fights.Count,
        };
    }

    private static JsonObject FightJson(FightDecisionReading fight)
    {
        var exceptions = new JsonObject();
        var counts = fight.ExceptionCounts();
        foreach (var pair in counts)
        {
            if (pair.Key == DecisionExceptionKind.Decidable)
                continue;
            var samples = new JsonArray();
            foreach (var parse in fight.Parses)
            {
                foreach (var exception in parse.Exceptions)
                {
                    if (samples.Count >= 5 || exception.Kind != pair.Key)
                        continue;
                    samples.Add(ExceptionJson(exception, parse.Ordinal));
                }
            }

            exceptions[ExceptionName(pair.Key)] = new JsonObject
            {
                ["n"] = pair.Value,
                ["samples"] = samples,
            };
        }

        return new JsonObject
        {
            ["set"] = fight.Set,
            ["fight"] = fight.Fight,
            ["parses"] = fight.Parses.Count,
            ["decisions"] = fight.Decisions,
            ["appliedDecisions"] = fight.AppliedDecisions,
            ["unappliedDecisions"] = fight.UnappliedDecisions,
            ["executableGcdCasts"] = fight.ExecutableGcdCasts,
            ["logGcdCasts"] = fight.LogGcdCasts,
            ["unexecutableGcdCasts"] = fight.UnexecutableGcdCasts,
            ["worldAcceptedGcds"] = fight.WorldAcceptedGcds,
            ["partitionOk"] = fight.PartitionOk,
            ["worldAgrees"] = fight.WorldAgrees,
            ["agreement"] = Round(fight.Agreement, 6),
            ["matches"] = fight.Matches,
            ["lagMs"] = new JsonObject
            {
                // 这两个是**逐 parse 值的汇总**，不是全体决策点的 pooled 分位：p50 取各 parse p50 的中位数，
                // p90 取最差 parse 的 p90。要判断 state-sensitive 用法请读每行 `lagMs`（pooled 值见报告说明）。
                ["p50MedianOfParses"] = Median(fight.Parses.Select(static parse => parse.LagP50Ms)),
                ["p90WorstParse"] = fight.Parses.Count == 0 ? 0 : fight.Parses.Max(static parse => parse.LagP90Ms),
                ["max"] = fight.Parses.Count == 0 ? 0 : fight.Parses.Max(static parse => parse.LagMaxMs),
                ["beyondOneFrame"] = fight.Parses.Sum(static parse => parse.LagBeyondFrame),
                ["beyondHalfSecond"] = fight.Parses.Sum(static parse => parse.LagBeyondHalfSecond),
            },
            ["exceptions"] = exceptions,
            ["verification"] = new JsonObject
            {
                ["rerun"] = fight.RerunIdentical,
                ["byteIdentical"] = fight.RerunIdentical,
                ["sampleFrames"] = fight.VerifySample,
                ["sampleIdentical"] = fight.SampleIdentical,
            },
        };
    }

    private static JsonObject ParseJson(FightDecisionReading fight, ParseDecisionReading parse) => new()
    {
        ["set"] = fight.Set,
        ["fight"] = fight.Fight,
        ["p"] = parse.Ordinal,
        ["rank"] = parse.Parse.Rank,
        ["report"] = parse.Parse.ReportId,
        ["fightId"] = parse.Parse.FightId,
        ["player"] = parse.Parse.Player,
        ["server"] = parse.Parse.Server,
        ["durationMs"] = parse.Parse.DurationMs,
        ["gcdDurationMs"] = parse.GcdDurationMs,
        ["decisions"] = parse.DecidableCycles,
        ["appliedDecisions"] = parse.AppliedCycles,
        ["matches"] = parse.Matches,
        ["agreement"] = Round(parse.Agreement, 6),
        ["humanInCandidates"] = Round(parse.HumanInCandidates, 6),
        ["executableGcdCasts"] = parse.ExecutableGcdCasts,
        ["logGcdCasts"] = parse.LogGcdCasts,
        ["unexecutableGcdCasts"] = parse.UnexecutableGcdCasts,
        ["unsubmittedGcdCasts"] = parse.UnsubmittedGcdCasts,
        ["worldAcceptedGcds"] = parse.WorldAcceptedGcds,
        ["worldGcdSubmissions"] = parse.WorldGcdSubmissions,
        ["partitionOk"] = parse.PartitionOk,
        ["worldAgrees"] = parse.WorldAgrees,
        ["lagMs"] = new JsonObject
        {
            ["p50"] = parse.LagP50Ms,
            ["p90"] = parse.LagP90Ms,
            ["max"] = parse.LagMaxMs,
            ["beyondOneFrame"] = parse.LagBeyondFrame,
            ["beyondHalfSecond"] = parse.LagBeyondHalfSecond,
        },
        ["exceptions"] = ExceptionCountsJson(parse),
    };

    private static JsonObject ExceptionCountsJson(ParseDecisionReading parse)
    {
        var counts = new Dictionary<DecisionExceptionKind, int>();
        foreach (var kind in Enum.GetValues<DecisionExceptionKind>())
            counts[kind] = 0;
        foreach (var exception in parse.Exceptions)
            counts[exception.Kind]++;
        var json = new JsonObject();
        foreach (var kind in Enum.GetValues<DecisionExceptionKind>())
        {
            if (kind == DecisionExceptionKind.Decidable)
                continue;
            json[ExceptionName(kind)] = counts[kind];
        }

        return json;
    }

    private static JsonObject ExceptionJson(DecisionException exception, int parse) => new()
    {
        ["p"] = parse,
        ["kind"] = ExceptionName(exception.Kind),
        ["logT"] = exception.LogAtMs,
        ["t"] = exception.AtMs,
        ["id"] = exception.ActionId,
        ["window"] = exception.Window,
        ["why"] = exception.Detail,
    };

    /// <summary>例外类的稳定名字（JSON 键）。</summary>
    internal static string ExceptionName(DecisionExceptionKind kind) => kind switch
    {
        DecisionExceptionKind.Decidable => "decidable",
        DecisionExceptionKind.NoTarget => "no-target",
        DecisionExceptionKind.Untargetable => "untargetable",
        DecisionExceptionKind.Dead => "dead",
        DecisionExceptionKind.Stop => "stop",
        DecisionExceptionKind.GcdNotReady => "gcd-not-ready",
        DecisionExceptionKind.Unmapped => "unmapped",
        DecisionExceptionKind.Unsubmitted => "unsubmitted",
        DecisionExceptionKind.Rejected => "rejected",
        DecisionExceptionKind.Precondition => "precondition",
        DecisionExceptionKind.Blacklisted => "blacklisted",
        _ => kind.ToString().ToLowerInvariant(),
    };
}
