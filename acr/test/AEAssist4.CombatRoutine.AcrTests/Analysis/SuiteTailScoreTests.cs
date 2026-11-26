using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Analysis;

// 尾部读数：worst-case、加权总体标准差、两条权重为 0 时的退化，以及四条硬下限门。
// 只测"算得对不对"——门不进目标、不改判定链，这条由 `SuiteTailScore` 的构造本身保证。
public sealed class SuiteTailScoreTests
{
    [Fact]
    public void Worst_PicksTheLowestObjective()
    {
        var scenarios = Scenes(("a", 2.0), ("b", 1.0), ("c", 1.5));
        var results = new[] { Episode(100), Episode(50), Episode(75) };

        var tail = SuiteTailScore.Compute(scenarios, results);

        Assert.Equal("b", tail.WorstScene);
        Assert.Equal(50, tail.WorstObjective, 6);
    }

    [Fact]
    public void Stdev_IsWeightedPopulationStdev()
    {
        // 权重 1 / 3，objective 10 / 20：mean = (1×10 + 3×20) / 4 = 17.5；
        // 方差 = (1×(10−17.5)² + 3×(20−17.5)²) / 4 = (56.25 + 18.75) / 4 = 18.75；stdev = √18.75 ≈ 4.3301。
        var scenarios = Scenes(("a", 1.0), ("b", 3.0));
        var results = new[] { Episode(10), Episode(20) };

        var tail = SuiteTailScore.Compute(scenarios, results);

        Assert.Equal(17.5, tail.WeightedMean, 6);
        Assert.Equal(Math.Sqrt(18.75), tail.Stdev, 6);
    }

    [Fact]
    public void Stdev_IsZeroWhenScenesAgree()
    {
        var tail = SuiteTailScore.Compute(Scenes(("a", 1.0), ("b", 2.0)), [Episode(42), Episode(42)]);

        Assert.Equal(0, tail.Stdev, 9);
        Assert.Equal(42, tail.Score, 6);
    }

    [Fact]
    public void ZeroWeights_DegradeToTheWeightedMean()
    {
        var scenarios = Scenes(("a", 1.0), ("b", 1.0), ("c", 1.0));
        var results = new[] { Episode(100), Episode(50), Episode(75) };

        var tail = SuiteTailScore.Compute(scenarios, results, worstWeight: 0, stdevWeight: 0);

        Assert.Equal(tail.WeightedMean, tail.Score, 9);
        Assert.Equal(75, tail.Score, 6);
    }

    [Fact]
    public void Score_DropsWhenTheWorstSceneDegrades()
    {
        var scenarios = Scenes(("a", 1.0), ("b", 1.0), ("c", 1.0));
        var healthy = SuiteTailScore.Compute(scenarios, [Episode(100), Episode(90), Episode(80)]);
        var degraded = SuiteTailScore.Compute(scenarios, [Episode(100), Episode(90), Episode(60)]);
        var meanOnly = SuiteTailScore.Compute(scenarios, [Episode(100), Episode(90), Episode(60)], worstWeight: 0, stdevWeight: 0);

        Assert.True(degraded.Score < healthy.Score, $"{degraded.Score} should be below {healthy.Score}");
        Assert.True(degraded.Score < meanOnly.Score, "worst-case term must pull the score below the mean");
    }

    [Fact]
    public void Floors_PassOnACleanSuite()
    {
        var tail = SuiteTailScore.Compute(
            Scenes(("a", 1.0), ("b", 1.0)),
            [Episode(100, dotUptime: 1.0f, songLapseMs: 0, weaveDenied: 0, noteSkippedSong: 0),
             Episode(90, dotUptime: 0.995f, songLapseMs: 0, weaveDenied: 0, noteSkippedSong: 2)]);

        Assert.True(tail.FloorsPassed);
        Assert.Equal(
            "floors dotUptime=99.50% (2/2 scenes) songLapse=0ms weaveDenied=0 noteSkipped=2 -> PASS",
            tail.DescribeFloorsLine());
    }

    [Fact]
    public void WeightedMean_MatchesTheAggregateOfTheSameSuite()
    {
        // 尾部读数的 mean 与 `aggregate objective=` 必须同源同值，不许各算一份。
        var scenarios = Scenes(("a", 2.0), ("b", 1.0), ("c", 1.5));
        var results = new[] { Episode(100), Episode(50), Episode(75) };

        var tail = SuiteTailScore.Compute(scenarios, results);

        Assert.Equal(EpisodeSuite.Aggregate(scenarios, results), tail.WeightedMean, 9);
    }

    [Fact]
    public void FailOnFloors_DefaultsOff_SoAFailingFloorKeepsExitCodeZero()
    {
        var options = CliOptions.Parse(["eval", "--suite=selection", "--allow-research"]);
        var tail = SuiteTailScore.Compute(Scenes(("a", 1.0)), [Episode(100, songLapseMs: 8_600)]);

        Assert.False(tail.FloorsPassed);
        Assert.False(options.FailOnFloors);
        Assert.Equal(0, EvalCommand.FloorsExitCode(options, tail));
    }

    [Fact]
    public void FailOnFloors_TurnsAFailingFloorIntoExitCodeOne()
    {
        var options = CliOptions.Parse(["eval", "--suite=selection", "--allow-research", "--fail-on-floors"]);
        var passing = SuiteTailScore.Compute(Scenes(("a", 1.0)), [Episode(100)]);
        var failing = SuiteTailScore.Compute(Scenes(("a", 1.0)), [Episode(100, weaveDenied: 1)]);

        Assert.True(options.FailOnFloors);
        Assert.Equal(0, EvalCommand.FloorsExitCode(options, passing));
        Assert.Equal(1, EvalCommand.FloorsExitCode(options, failing));
    }

    [Fact]
    public void Floors_DotUptimeBelowThresholdFailsAndNamesTheScene()
    {
        var scenarios = Scenes(("a", 1.0), ("b", 1.0));

        var tail = SuiteTailScore.Compute(
            scenarios,
            [Episode(100, dotUptime: 1.0f), Episode(90, dotUptime: 0.98f)]);

        Assert.False(tail.FloorsPassed);
        var floor = Assert.Single(tail.Floors, reading => reading.Name == "dotUptime");
        Assert.False(floor.Passed);
        Assert.Equal(["b"], floor.FailedScenes);
        Assert.Contains("-> FAIL(dotUptime:b)", tail.DescribeFloorsLine(), StringComparison.Ordinal);
    }

    [Fact]
    public void Floors_SkipDotUptimeOnDotBlockedScenes()
    {
        // DoT 被场景禁用的场次没有 DoT 可维持：覆盖率恒 0，不该让门永久 FAIL。
        var tail = SuiteTailScore.Compute(
            [new("locked", DotBlocked: true, FitnessWeight: 1.0), new("a", FitnessWeight: 1.0)],
            [Episode(100, dotUptime: 0f), Episode(90, dotUptime: 1f)]);

        Assert.True(tail.FloorsPassed);
        Assert.Equal("dotUptime=100.00% (1/2 scenes, DotBlocked skipped)", tail.Floors[0].Name + "=" + tail.Floors[0].Value);
    }

    [Fact]
    public void Floors_SongLapseMustBeExactlyZero()
    {
        var tail = SuiteTailScore.Compute(
            Scenes(("a", 1.0), ("b", 1.0)),
            [Episode(100, songLapseMs: 0), Episode(90, songLapseMs: 1)]);

        Assert.False(tail.FloorsPassed);
        var floor = Assert.Single(tail.Floors, reading => reading.Name == "songLapse");
        Assert.False(floor.Passed);
        Assert.Equal(["b"], floor.FailedScenes);
        Assert.Equal("1ms", floor.Value);
    }

    [Fact]
    public void Floors_WeaveDeniedMustBeExactlyZero()
    {
        var tail = SuiteTailScore.Compute(
            Scenes(("a", 1.0), ("b", 1.0)),
            [Episode(100), Episode(90, weaveDenied: 1)]);

        Assert.False(tail.FloorsPassed);
        var floor = Assert.Single(tail.Floors, reading => reading.Name == "weaveDenied");
        Assert.False(floor.Passed);
        Assert.Equal(["b"], floor.FailedScenes);
    }

    [Fact]
    public void Floors_NoteSkippedAllowsTwoPerScene()
    {
        var scenarios = Scenes(("a", 1.0), ("b", 1.0));

        var allowed = SuiteTailScore.Compute(scenarios, [Episode(100, noteSkippedSong: 2), Episode(90)]);
        var denied = SuiteTailScore.Compute(scenarios, [Episode(100, noteSkippedSong: 3), Episode(90)]);

        Assert.True(allowed.FloorsPassed);
        Assert.False(denied.FloorsPassed);
        var floor = Assert.Single(denied.Floors, reading => reading.Name == "noteSkipped");
        Assert.Equal(["a"], floor.FailedScenes);
    }

    [Fact]
    public void ScoreLine_PrintsTheAgreedShape()
    {
        // 权重各 1，objective 100 / 80：mean = 90，stdev = 10，score = 90 − 0.5×10 − 0.5×10 = 80。
        var tail = SuiteTailScore.Compute(Scenes(("a", 1.0), ("b", 1.0)), [Episode(100), Episode(80)]);

        Assert.Equal(
            "tail score=80.00 mean=90.00 worst=b:80.00 stdev=10.00 worstWeight=0.50 stdevWeight=0.50",
            tail.DescribeScoreLine());
    }

    [Fact]
    public void FromScores_UsesTheSameFormulaAsCompute()
    {
        // loss 口径走 `FromScores`：同一批权重与同一批分数，两条入口必须逐位一致。
        var scenarios = Scenes(("a", 2.0), ("b", 1.0), ("c", 1.5));
        var results = new[] { Episode(100), Episode(50), Episode(75) };
        double[] scores = [.. results.Select(result => result.ObjectiveValue)];

        var fromResults = SuiteTailScore.Compute(scenarios, results);
        var fromScores = SuiteTailScore.FromScores(scenarios, scores);

        Assert.Equal(fromResults.WeightedMean, fromScores.WeightedMean, 9);
        Assert.Equal(fromResults.WorstScene, fromScores.WorstScene);
        Assert.Equal(fromResults.WorstObjective, fromScores.WorstObjective, 9);
        Assert.Equal(fromResults.Stdev, fromScores.Stdev, 9);
        Assert.Equal(fromResults.Score, fromScores.Score, 9);
        Assert.Equal(fromResults.DescribeScoreLine(), fromScores.DescribeScoreLine());
        // 损失不是 objective：`FromScores` 不带 floors，门不会被 loss 分数误判成通过或失败。
        Assert.Empty(fromScores.Floors);
        Assert.True(fromScores.FloorsPassed);
    }

    [Fact]
    public void FromScores_AcceptsNegativeLossStates()
    {
        // 复活后打得比孪生更好是无状态损失（负数），尾部公式必须原样算，不夹到 0。
        var scenarios = Scenes(("a", 1.0), ("b", 1.0));
        double[] scores = [200, -300];

        var tail = SuiteTailScore.FromScores(scenarios, scores);

        // mean = (−300 + 200) / 2 = −50；总体 stdev = √((250² + (−250)²) / 2) = 250；
        // score = mean + 0.5×(worst − mean) − 0.5×stdev = −50 − 125 − 125 = −300。
        Assert.Equal(-50, tail.WeightedMean, 9);
        Assert.Equal("b", tail.WorstScene);
        Assert.Equal(-300, tail.WorstObjective, 9);
        Assert.Equal(250, tail.Stdev, 9);
        Assert.Equal(-300, tail.Score, 9);
    }

    // 只读读数：场景只需要名字、权重与"是否禁用 DoT"，其余交给默认值。
    private static EpisodeScenario[] Scenes(params (string Name, double Weight)[] scenes) =>
        [.. scenes.Select(scene => new EpisodeScenario(scene.Name, FitnessWeight: scene.Weight))];

    // `ActiveMs = 120_000` 时 `ObjectiveValue` 恰好等于 `RatedPotency`，objective 可以直接当整数写。
    private static EpisodeResult Episode(
        double objective,
        float dotUptime = 1f,
        long songLapseMs = 0,
        int weaveDenied = 0,
        int noteSkippedSong = 0) =>
        new()
        {
            Scenario = "probe",
            Schedule = "probe",
            DurationMs = 120_000,
            ForcedIdleMs = 0,
            InvulnerableMs = 0,
            ActiveMs = 120_000,
            ExpectedGcds = 0,
            TotalPotency = 0,
            DirectPotency = 0,
            DotPotency = 0,
            WeightedPotency = (float)objective,
            RatedPotency = objective,
            WeightedDirectPotency = (float)objective,
            WeightedDotPotency = 0,
            DamageDealt = 0,
            ExpectedDamage = 0,
            PartyDamage = 0,
            PartyBuffDamage = 0,
            GcdSubmissions = 0,
            OgcdSubmissions = 0,
            DistinctActions = 0,
            GcdGaps = 0,
            FirstGcdMs = 0,
            MinGcdIntervalMs = 0,
            AverageGcdIntervalMs = 0,
            MaxGcdIntervalMs = 0,
            DotUptime = dotUptime,
            WastedBurstMs = 0,
            ControlViolations = 0,
            Trace = [],
            UsedActions = new Dictionary<uint, int>(),
            Failures = new Dictionary<ErrorCode, int>(),
            Decisions = [],
            Observability = new ObservabilityReadings
            {
                HasPolicyState = true,
                SongLapseMs = songLapseMs,
                SongLapseCount = songLapseMs == 0 ? 0 : 1,
                WeaveDenied = weaveDenied,
                NoteSkippedSong = noteSkippedSong,
            },
        };
}
