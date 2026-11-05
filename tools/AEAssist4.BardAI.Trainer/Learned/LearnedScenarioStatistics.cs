namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>把一批 <see cref="LearnedScenario"/> 归约成 <see cref="LearnedScenarioSummary"/>（纯函数，不读世界）。</summary>
public static class LearnedScenarioStatistics
{
    /// <summary>生成器标识（写进摘要，便于追溯参数表版本）。</summary>
    public const string GeneratorTag = "LearnedScenarioGenerator (plan D6, H4, H5)";

    /// <summary>对场景列表做统计；列表为空抛出。</summary>
    public static LearnedScenarioSummary Summarize(IReadOnlyList<LearnedScenario> scenarios)
    {
        ArgumentNullException.ThrowIfNull(scenarios);
        if (scenarios.Count == 0)
            throw new ArgumentException("At least one scenario is required.", nameof(scenarios));

        var lengths = new List<long>(scenarios.Count);
        var lifetimes = new List<long>();
        var intervals = new List<long>();
        var forbiddenCounts = new List<long>(scenarios.Count);
        var forbiddenDurations = new List<long>();
        var offsets = new List<long>(scenarios.Count);
        var fallbackBurstCounts = new List<long>();
        var horizonsFull = 0;
        var fallback = 0;
        var primaryDelayed = 0;
        var targetTotal = 0;
        var targetPartial = 0;
        var twoTargetScenarios = 0;
        var twoTargetBlacklisted = 0;
        var targetCounts = new Dictionary<string, int>(StringComparer.Ordinal) { ["1"] = 0, ["2"] = 0 };

        foreach (var scenario in scenarios)
        {
            lengths.Add(scenario.LengthMs);
            offsets.Add(scenario.WindowStartOffsetMs);
            forbiddenCounts.Add(scenario.ForbiddenSegments.Count);
            foreach (var segment in scenario.ForbiddenSegments)
                forbiddenDurations.Add(segment.EndMs - segment.StartMs);

            if (scenario.KnownHorizonMs == scenario.LengthMs)
                horizonsFull++;
            if (scenario.UsesFallbackAxis)
            {
                fallback++;
                fallbackBurstCounts.Add(scenario.FallbackBurstStartsMs.Count);
            }

            var targetCount = scenario.Targets.Count;
            targetCounts[targetCount.ToString(System.Globalization.CultureInfo.InvariantCulture)]++;
            if (targetCount == 2)
            {
                twoTargetScenarios++;
                if (scenario.DotBlacklistDataIds.Count > 0)
                    twoTargetBlacklisted++;
            }

            if (scenario.Targets[0].SpawnMs > 0)
                primaryDelayed++;

            foreach (var target in scenario.Targets)
            {
                targetTotal++;
                if (target.Targetable.Count > 0)
                    targetPartial++;
                if (target.DespawnMs is { } despawn)
                    lifetimes.Add(despawn - target.SpawnMs);
                foreach (var interval in target.Targetable)
                    intervals.Add(interval.DurationMs);
            }
        }

        var n = scenarios.Count;
        return new LearnedScenarioSummary(
            GeneratorTag,
            n,
            scenarios[0].Seed,
            scenarios[^1].Seed,
            (double)fallback / n,
            targetCounts,
            (double)primaryDelayed / n,
            targetTotal == 0 ? 0 : (double)targetPartial / targetTotal,
            twoTargetScenarios == 0 ? 0 : (double)twoTargetBlacklisted / twoTargetScenarios,
            (double)horizonsFull / n,
            LearnedScenarioDistribution.Of(lengths, 60_000),
            LearnedScenarioDistribution.Of(lifetimes, 20_000),
            LearnedScenarioDistribution.Of(intervals, 10_000),
            LearnedScenarioDistribution.Of(forbiddenCounts, 1),
            LearnedScenarioDistribution.Of(forbiddenDurations, 5_000),
            LearnedScenarioDistribution.Of(offsets, 2_000),
            LearnedScenarioDistribution.Of(fallbackBurstCounts, 1));
    }
}
