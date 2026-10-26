using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>一个不一致决策点上的两个 Q 与后悔：`regret = Q(human) − Q(ours)`（正 = 我们那一发更差）。</summary>
internal sealed record RegretDecision(
    int Parse,
    int Index,
    long AtMs,
    long LogAtMs,
    string Ours,
    string Human,
    string OurClass,
    string HumanClass,
    double OurQ,
    double HumanQ)
{
    /// <summary>后悔（绝对期望伤害 + 团辅伤害）。正 = 我们的选择更差。</summary>
    internal double Regret => HumanQ - OurQ;

    /// <summary>相对后悔（分母 = Q(ours)）；Q(ours) ≤ 0 时 null。</summary>
    internal double? Relative => OurQ > 0d ? Regret / OurQ : null;
}

/// <summary>一个后悔分桶：键、决策数、后悔之和、以及"这些决策里后悔为正的比例"。</summary>
internal sealed record RegretBucket(string Key, int N, double SumRegret, int Positive)
{
    internal double Mean => N == 0 ? 0d : SumRegret / N;
}

/// <summary>
/// D2 的后悔评估：在**重放状态**上把人类那一发与我们的那一发各续跑一次到战斗结束
/// （`Q = ExpectedDamage + PartyBuffDamage`，与 `eval ceiling` 同一个目标与同一个生产策略），
/// `regret = Q(human) − Q(ours)`。
///
/// 续跑复用 D1 的同一根 host：`switchAtMs` 之前照旧重放日志（含人类的 oGCD），到决策帧交给
/// `PolicyRotationHost`，第一发 GCD 用 `ForcedDecisionPlan` 钉成要评估的动作，之后一路生产策略跑到结束。
/// 不需要世界 fork，也不需要重写时序。
///
/// 三条纪律：
///   * **只评可评的**：`humanApplied`（世界接受过人类那一发）、`humanInCands`（那一发在策略候选面里）、
///     以及滞后 ≤ 500 ms（状态可信）三条件都成立才算候选；不成立的逐类计数，不补 0。
///   * **确定性抽样**：每条 parse 等距取最多 N 个（`--regret=N`），顺序 = 决策序号。
///   * 强制没落地（`ForcedApplied != 1`）或掉出候选面（`ForcedMisses > 0`）→ 不可评，写原因。
/// </summary>
internal static class DecisionRegret
{
    /// <summary>状态可信的滞后上限（毫秒）：超过它，决策帧的状态可能已含人类"之后"的 oGCD 效果。</summary>
    internal const long MaxLagMs = 500;

    /// <summary>跑一个副本的后悔评估（并行；结果按决策序号装配）。</summary>
    internal static RegretReport Run(
        FightDecisionReading fight,
        FightSchedule schedule,
        float[] weights,
        int perParse,
        int stepMs,
        int workers)
    {
        ArgumentNullException.ThrowIfNull(fight);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(weights);
        if (perParse <= 0)
            throw new ArgumentOutOfRangeException(nameof(perParse), perParse, "--regret must be at least 1.");
        if (workers < 1)
            throw new ArgumentOutOfRangeException(nameof(workers), workers, "--workers must be at least 1.");

        var candidates = 0;
        var notApplied = 0;
        var notInCandidates = 0;
        var tooLate = 0;
        var selected = new List<(ParseDecisionReading Parse, DecisionPoint Point)>();
        foreach (var parse in fight.Parses)
        {
            var eligible = new List<DecisionPoint>();
            foreach (var point in parse.Points)
            {
                if (point.Probe.Chosen == point.Human)
                    continue;
                if (!point.HumanApplied)
                {
                    notApplied++;
                    continue;
                }

                if (!point.HumanInCandidates)
                {
                    notInCandidates++;
                    continue;
                }

                if (point.AtMs - point.LogAtMs > MaxLagMs)
                {
                    tooLate++;
                    continue;
                }

                eligible.Add(point);
            }

            candidates += eligible.Count;
            foreach (var index in DecisionsCommand.SampleIndices(eligible.Count, perParse))
                selected.Add((parse, eligible[index]));
        }

        var rows = new RegretDecision[selected.Count];
        var failures = new string[selected.Count];
        Parallel.For(
            0,
            selected.Count,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Min(workers, Math.Max(1, selected.Count)) },
            item =>
            {
                var (parse, point) = selected[item];
                var ours = point.Probe.Chosen
                           ?? throw new InvalidDataException(
                               "a regret candidate with a null policy choice reached the evaluator.");
                var human = Evaluate(parse, point, point.Human, schedule, weights, stepMs);
                var mine = Evaluate(parse, point, ours, schedule, weights, stepMs);
                if (!human.Evaluable || !mine.Evaluable)
                {
                    failures[item] = !human.Evaluable ? $"human: {human.Reason}" : $"ours: {mine.Reason}";
                    return;
                }

                rows[item] = new RegretDecision(
                    parse.Ordinal,
                    point.Index,
                    point.AtMs,
                    point.LogAtMs,
                    DecisionJson.ActionName(ours),
                    DecisionJson.ActionName(point.Human),
                    ActionClass(ours),
                    ActionClass(point.Human),
                    mine.Q,
                    human.Q);
            });

        var evaluated = new List<RegretDecision>(rows.Length);
        var notEvaluable = new List<string>(selected.Count);
        for (var index = 0; index < rows.Length; index++)
        {
            if (rows[index] is null)
            {
                notEvaluable.Add(failures[index] ?? "unknown");
                continue;
            }

            evaluated.Add(rows[index]);
        }

        return new RegretReport(
            fight.Fight,
            perParse,
            candidates,
            selected.Count,
            evaluated.Count,
            notEvaluable.Count,
            notApplied,
            notInCandidates,
            tooLate,
            notEvaluable,
            evaluated);
    }

    // 一次续跑：前缀 = 日志重放，决策帧交给生产策略（可选强制动作），一路跑到 parse 的时长。
    private static (bool Evaluable, string? Reason, double Q) Evaluate(
        ParseDecisionReading parse,
        DecisionPoint point,
        BardAction action,
        FightSchedule schedule,
        float[] weights,
        int stepMs)
    {
        var durationMs = checked((int)Math.Min(int.MaxValue, Math.Max(1L, parse.Parse.DurationMs)));
        var scenario = EpisodeScenario.Free with { DurationMs = durationMs };
        var options = new EpisodeOptions(
            DurationMs: durationMs,
            StepMs: stepMs,
            EvaluationsPerStep: 2,
            Schedule: schedule,
            ProcScript: ProcScriptDeriver.Derive(parse.Parse.Actions));
        var policy = BardPolicy.Create(options.ToPolicyOptions(weights));
        policy.Reset();
        policy.Timeline = BardEpisodeRunner.ToTimeline(schedule);
        // 续跑起点锚回真实 episode 的同一时刻：否则 `ElapsedMs` 从 0 起算，"开场 10 秒"那条门
        //（开窗规划器不介入）会在战斗中途重新成立，Q 就不是同一个策略的续跑。
        policy.ResumeAt(point.Probe.State.ElapsedMs, point.AtMs);
        DecisionReplayHost? host = null;
        var runner = new BardEpisodeRunner(
            world =>
            {
                host = new DecisionReplayHost(
                    parse.Parse.Actions,
                    world,
                    policy,
                    schedule,
                    probe: false,
                    switchAtMs: point.AtMs,
                    forcedActionId: BardActions.Of(action).CanonicalId);
                return host;
            },
            pullReady: true,
            gcdDurationMs: parse.GcdDurationMs);
        var episode = runner.Run(options, scenario);
        if (host is null)
            return (false, "the continuation host was not built", 0d);
        if (host.ForcedMisses > 0)
        {
            return (false,
                "the forced action was not in the policy's candidate surface at the switch frame", 0d);
        }

        if (host.ForcedApplied != 1)
            return (false, "the forced decision was not applied at the switch frame", 0d);
        if (episode.ControlViolations != 0)
            return (false, $"the continuation reported {episode.ControlViolations} control violation(s)", 0d);
        return (true, null, episode.ObjectiveValue);
    }

    /// <summary>动作分类（后悔分桶用）：dot / song / burst / proc / filler / hold。</summary>
    internal static string ActionClass(BardAction? action)
    {
        if (action is not { } value)
            return "hold";
        var tags = BardActions.Of(value).Tags;
        if ((tags & (BardActionTag.Dot | BardActionTag.DotRefresh)) != 0)
            return "dot";
        if ((tags & BardActionTag.Song) != 0)
            return "song";
        if ((tags & (BardActionTag.BurstBuff | BardActionTag.BurstCooldown)) != 0)
            return "burst";
        if ((tags & BardActionTag.Proc) != 0)
            return "proc";
        return "filler";
    }
}

/// <summary>一个副本的 D2 后悔读数：抽样口径 + 逐类不可评计数 + 逐决策的两个 Q。</summary>
internal sealed record RegretReport(
    string Fight,
    int PerParse,
    int Candidates,
    int Selected,
    int Evaluated,
    int NotEvaluableCount,
    int NotAppliedMismatches,
    int NotInCandidatesMismatches,
    int TooLateMismatches,
    IReadOnlyList<string> NotEvaluableReasons,
    IReadOnlyList<RegretDecision> Decisions)
{
    /// <summary>后悔之和（只算可评的）。</summary>
    internal double SumRegret => Decisions.Sum(static decision => decision.Regret);

    /// <summary>
    /// 分桶：桶键 → (n, Σregret, 正后悔个数)。`side = "ours"` 按**我们选的那一发**分，
    /// `"human"` 按**人类选的那一发**分；同一条决策在两侧各进一个桶，值都是**同一个** `regret`
    /// ——正 = 人那一发更好（我们选差了，或没选人那一发）。两侧只是分组维度不同，不是两个量。
    /// </summary>
    internal IReadOnlyList<RegretBucket> Buckets(string side, bool byClass)
    {
        var sums = new SortedDictionary<string, (int N, double Sum, int Positive)>(StringComparer.Ordinal);
        foreach (var decision in Decisions)
        {
            var key = side == "ours"
                ? byClass ? decision.OurClass : decision.Ours
                : byClass ? decision.HumanClass : decision.Human;
            var value = decision.Regret;
            var current = sums.GetValueOrDefault(key);
            sums[key] = (current.N + 1, current.Sum + value, current.Positive + (value > 0d ? 1 : 0));
        }

        var rows = new List<RegretBucket>(sums.Count);
        foreach (var pair in sums)
            rows.Add(new RegretBucket(pair.Key, pair.Value.N, pair.Value.Sum, pair.Value.Positive));
        rows.Sort(static (left, right) =>
        {
            var bySum = right.SumRegret.CompareTo(left.SumRegret);
            return bySum != 0 ? bySum : string.CompareOrdinal(left.Key, right.Key);
        });
        return rows;
    }
}
