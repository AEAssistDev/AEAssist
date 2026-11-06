using System.Text;
using System.Text.Json;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 学习策略 P0-③：D6 场景生成器的门禁（计划 §4 D6、§3 H4/H5）。
/// 钉五件事：同种子逐位相等、异种子不同、参数区间（目标数/可选中段/寿命/战斗长度/黑名单/Forbidden）、
/// 生成的时间轴能被 `FightSchedule(TimelineSchedule)` 与 `SimulatedCombatWorld.SetSchedule` 接受、
/// fallback 比例约 25%；并把 1000 场的统计摘要落盘到 `artifacts/reports/scenarios/d6-summary.json`。
/// </summary>
public sealed class LearnedScenarioGeneratorTests
{
    private const int SummaryScenarios = 1000;

    static LearnedScenarioGeneratorTests() => TrainingWorld.Configure(allowResearch: true);

    [Fact]
    public void SameSeedProducesBitIdenticalScenario()
    {
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var first = LearnedScenarioGenerator.Generate(seed).CanonicalString();
            var second = LearnedScenarioGenerator.Generate(seed).CanonicalString();
            Assert.Equal(first, second);
        }
    }

    [Fact]
    public void DifferentSeedsProduceDifferentScenarios()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (ulong seed = 1; seed <= 500; seed++)
            seen.Add(LearnedScenarioGenerator.Generate(seed).CanonicalString());

        Assert.Equal(500, seen.Count);
    }

    [Fact]
    public void ScenariosStayInsideDeclaredRanges()
    {
        for (ulong seed = 1; seed <= SummaryScenarios; seed++)
        {
            var scenario = LearnedScenarioGenerator.Generate(seed);

            Assert.InRange(scenario.Targets.Count, 1, 2);
            Assert.InRange(scenario.LengthMs, LearnedScenarioGenerator.MinLengthMs, LearnedScenarioGenerator.MaxLengthMs);
            Assert.Equal(0, scenario.LengthMs % LearnedScenarioGenerator.StepMs);
            Assert.InRange(scenario.WindowStartOffsetMs, -LearnedScenarioGenerator.MaxWindowOffsetMs, LearnedScenarioGenerator.MaxWindowOffsetMs);
            Assert.InRange(scenario.KnownHorizonMs, LearnedScenarioGenerator.MinKnownHorizonMs, scenario.LengthMs);

            foreach (var target in scenario.Targets)
            {
                Assert.InRange(target.SpawnMs, 0, scenario.LengthMs - 1);
                var end = target.DespawnMs ?? scenario.LengthMs;
                Assert.True(end > target.SpawnMs, $"seed {seed}: target {target.Id} has no lifetime");

                if (target.DespawnMs is { } despawn)
                {
                    // 小怪：寿命 10–200 s（战斗长度更短时由长度截断，仍不低于 60 s）。
                    Assert.InRange(despawn - target.SpawnMs, LearnedScenarioGenerator.MinLifetimeMs, LearnedScenarioGenerator.MaxLifetimeMs);
                    Assert.True(despawn <= scenario.LengthMs);
                }

                foreach (var interval in target.Targetable)
                {
                    Assert.InRange(interval.DurationMs, LearnedScenarioGenerator.MinTargetableMs, LearnedScenarioGenerator.MaxTargetableMs);
                    Assert.True(interval.StartMs >= target.SpawnMs && interval.EndMs <= end,
                        $"seed {seed}: targetable {interval} escapes the lifetime of {target.Id}");
                }
            }

            // 黑名单：只能是小怪、只在双目标里出现，且必须指向场景里真实存在的目标。
            Assert.True(scenario.DotBlacklistDataIds.All(dataId => dataId == LearnedScenarioGenerator.SecondaryDataId));
            if (scenario.Targets.Count == 1)
                Assert.Empty(scenario.DotBlacklistDataIds);
            foreach (var dataId in scenario.DotBlacklistDataIds)
                Assert.Contains(scenario.Targets, target => target.DataId == dataId);

            // Forbidden：个数 0..3、段长 10–30 s、升序且互不重叠、落在战斗之内。
            Assert.InRange(scenario.ForbiddenSegments.Count, 0, LearnedScenarioGenerator.MaxForbiddenSegments);
            for (var index = 0; index < scenario.ForbiddenSegments.Count; index++)
            {
                var (start, end) = scenario.ForbiddenSegments[index];
                Assert.InRange(end - start, LearnedScenarioGenerator.MinForbiddenMs, LearnedScenarioGenerator.MaxForbiddenMs);
                Assert.True(start >= 0 && end <= scenario.LengthMs, $"seed {seed}: forbidden [{start},{end}) outside the fight");
                if (index > 0)
                    Assert.True(start >= scenario.ForbiddenSegments[index - 1].EndMs, $"seed {seed}: forbidden segments overlap");
            }

            // fallback 爆发只在 fallback 场景出现；起点固定为 k·120 s（不加窗口偏移），递增且落在战斗之内。
            if (!scenario.UsesFallbackAxis)
                Assert.Empty(scenario.FallbackBurstStartsMs);
            for (var index = 0; index < scenario.FallbackBurstStartsMs.Count; index++)
            {
                var start = scenario.FallbackBurstStartsMs[index];
                Assert.Equal(index * LearnedScenarioGenerator.CycleMs, start);
                Assert.True(start < scenario.LengthMs);
            }
        }
    }

    [Fact]
    public void PolicyVisibleForbiddenSegmentsStopAtKnownHorizon()
    {
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var scenario = LearnedScenarioGenerator.Generate(seed);
            var visible = scenario.VisibleForbiddenSegments();

            Assert.All(visible, segment => Assert.True(segment.StartMs < scenario.KnownHorizonMs));
            var hidden = scenario.ForbiddenSegments.Count - visible.Count;
            Assert.True(hidden >= 0);
            if (scenario.KnownHorizonMs == scenario.LengthMs)
                Assert.Equal(scenario.ForbiddenSegments.Count, visible.Count);
        }
    }

    [Fact]
    public void GeneratedTimelinesAreAcceptedByFightScheduleAndWorld()
    {
        for (ulong seed = 1; seed <= 100; seed++)
        {
            var scenario = LearnedScenarioGenerator.Generate(seed);
            var timeline = scenario.ToTimelineSchedule();

            var schedule = new FightSchedule(timeline);
            Assert.Equal(scenario.LengthMs, schedule.LengthMs);
            Assert.Equal(scenario.Targets.Count, schedule.Timeline.Targets.Count);

            var world = TrainingWorld.Create(pullReady: true);
            world.SetSchedule(schedule);
            Assert.Equal(scenario.Targets.Count, world.TimelineTargets.Length);
        }
    }

    [Fact]
    public void FallbackShareIsAboutTwentyFivePercent()
    {
        var fallback = 0;
        for (ulong seed = 1; seed <= SummaryScenarios; seed++)
        {
            if (LearnedScenarioGenerator.Generate(seed).UsesFallbackAxis)
                fallback++;
        }

        var ratio = (double)fallback / SummaryScenarios;
        Assert.InRange(ratio, 0.20, 0.30);
    }

    [Fact]
    public void WritesThousandScenarioSummaryArtifact()
    {
        var scenarios = new LearnedScenario[SummaryScenarios];
        for (var index = 0; index < SummaryScenarios; index++)
            scenarios[index] = LearnedScenarioGenerator.Generate((ulong)(index + 1));

        var summary = LearnedScenarioStatistics.Summarize(scenarios);
        Assert.Equal(SummaryScenarios, summary.Scenarios);

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };
        var json = JsonSerializer.Serialize(summary, options);

        var path = Path.Combine(RepoRoot(), "artifacts", "reports", "scenarios", "d6-summary.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Assert.True(File.Exists(path));
    }

    // 从测试输出目录向上找 `AEAssist4.sln`（与 DataBoundaryTests 同口径）；找不到就失败，不写到别处。
    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("AEAssist4.sln was not found above the test output directory.");
    }
}
