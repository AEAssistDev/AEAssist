using AEAssist.ACR.BardAI.Decision;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.BardAI.Trainer.Scenario;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 「按侧约束档」的贯通门禁：候选侧（表策略）必须真的在候选档下重放，基线侧（生产贪心）必须仍是生产档。
///
/// <para>
/// 这里跑一次最小重放：`PriorityTableEvaluator` 的 `inspect` 钩子拿到的是宿主**实际生效**的
/// <see cref="RoutineHost.ConstraintProfile"/>，不是命令行的回显——两边一旦接错，差值就会混进
/// "基线也被放宽了"，而读数上看不出来。合成序列只有两发 GCD，目的是让重放足够短。
/// </para>
/// </summary>
public sealed class PriorityTableCandidateProfileTests
{
    [Fact]
    public void TheCandidateReplayUsesTheCandidateProfileWhileTheBaselineStaysOnProduction()
    {
        Assert.True(
            BardConstraintProfile.TryParse("hard+order", out var candidateProfile),
            "the documented wide profile must parse");

        var observed = new List<BardConstraintProfile>();
        var evaluator = new PriorityTableEvaluator(
            RepositoryPath.Resolve(ScenarioConstants.DataRoot),
            PolicyAssembly.Default,
            BardConstraintProfile.Default,
            candidateProfile,
            inspect: host => observed.Add(host.ConstraintProfile));

        var replica = new PriorityDevReplica(
            "reference",
            Rank: 1,
            Sequence(),
            LandscapeSource.Resolve("reference", "free"));

        // 表为 null = 基线侧：生产贪心，档位必须与加这个开关之前相同。
        var baseline = evaluator.Replay(replica, table: null);
        Assert.Null(baseline.Error);
        Assert.Single(observed);
        Assert.Equal(BardConstraintProfile.Default, observed[0]);

        // 给一张空表 = 候选侧：空表逐条退回贪心，但宿主档位已经换成宽域。
        var candidate = evaluator.Replay(replica, new PriorityTable());
        Assert.Null(candidate.Error);
        Assert.Equal(2, observed.Count);
        Assert.Equal(candidateProfile, observed[1]);
        Assert.NotEqual(observed[0], observed[1]);

        // 评估器自己也要能报出两侧档位（命令层与报告靠它打印）。
        Assert.Equal(BardConstraintProfile.Default, evaluator.Profile);
        Assert.Equal(candidateProfile, evaluator.CandidateProfile);
    }

    [Fact]
    public void TheTableRecordsTheCandidateProfileAndReadsItBack()
    {
        var table = new PriorityTable();
        Assert.Equal("all", table.CandidateProfile);

        table.CandidateProfile = "hard+order";
        var path = Path.Combine(Path.GetTempPath(), "AEAssist4.PriorityTable", Guid.NewGuid().ToString("N") + ".json");
        try
        {
            table.Write(path);
            Assert.Contains("\"candidateProfile\": \"hard+order\"", File.ReadAllText(path), StringComparison.Ordinal);

            var loaded = PriorityTable.Load(path);
            Assert.Equal("hard+order", loaded.CandidateProfile);
            Assert.Equal(table.ToJson(), loaded.ToJson());
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void TheSetEvaluationReplaysTheCandidateUnderTheWideProfile()
    {
        Assert.True(
            BardConstraintProfile.TryParse("hard+order", out var candidateProfile),
            "the documented wide profile must parse");

        var observed = new List<BardConstraintProfile>();
        var evaluator = new PriorityTableEvaluator(
            RepositoryPath.Resolve(ScenarioConstants.DataRoot),
            PolicyAssembly.Default,
            BardConstraintProfile.Default,
            candidateProfile,
            inspect: host => observed.Add(host.ConstraintProfile));

        // 验收路径（20 副本那条）走 EvaluateSet：两侧档位在这里接错，CI 会当场红，
        // 而不是等到一份"看似合理"的报告才发现基线也被放宽了。
        var eval = evaluator.EvaluateSet("reference", 1, "free", new PriorityTable(), threads: 1);

        Assert.Equal(2, observed.Count);
        Assert.Equal(BardConstraintProfile.Default, observed[0]);
        Assert.Equal(candidateProfile, observed[1]);
        Assert.Equal(1, eval.Eval.Copies);
    }

    private static FflogsReferenceSequence Sequence() => new()
    {
        Rank = 1,
        Player = "Synthetic",
        Server = "Test",
        ReportId = "SYNTHPROFILE",
        FightId = 1,
        BardActorId = 1,
        ADps = 0,
        RDps = 0,
        DurationMs = 12_000,
        Actions =
        [
            new FflogsReferenceSequence.ActionRow
            {
                T = 1_000,
                Id = 7_406,
                Name = string.Empty,
                Kind = "gcd",
                Mapped = true,
                Target = "boss",
            },
            new FflogsReferenceSequence.ActionRow
            {
                T = 3_500,
                Id = 7_407,
                Name = string.Empty,
                Kind = "gcd",
                Mapped = true,
                Target = "boss",
            },
        ],
    };
}
