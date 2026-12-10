using AEAssist.ACR.BardAI.Decision;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.BardAI.Trainer.Scenario;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 「按侧约束档」的贯通门禁：候选侧（表策略）在候选档下重放，基线侧（生产贪心）仍是生产档。
/// 钩子拿到的是宿主实际生效的 <see cref="RoutineHost.ConstraintProfile"/>，不是命令行回显；
/// 合成序列只有两发 GCD，让重放足够短。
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
        var baseline = evaluator.Replay(replica, table: null, decisions: null, out _);
        Assert.Null(baseline.Error);
        Assert.Single(observed);
        Assert.Equal(BardConstraintProfile.Default, observed[0]);

        // 给一张空表 = 候选侧：空表逐条退回贪心，但宿主档位已经换成宽域。
        var candidate = evaluator.Replay(replica, new PriorityTable(), decisions: null, out _);
        Assert.Null(candidate.Error);
        Assert.Equal(2, observed.Count);
        Assert.Equal(candidateProfile, observed[1]);
        Assert.NotEqual(observed[0], observed[1]);

        // 评估器自己也要能报出两侧档位（命令层与报告靠它打印）。
        Assert.Equal(BardConstraintProfile.Default, evaluator.Profile);
        Assert.Equal(candidateProfile, evaluator.CandidateProfile);
    }

    [Fact]
    public void TheSetEvaluationReplaysTheCandidateUnderTheWideProfile()
    {
        Assert.True(
            BardConstraintProfile.TryParse("hard+order", out var candidateProfile),
            "the documented wide profile must parse");

        // 禁止依赖 gitignore 的 artifacts/fflogs：现写临时集（1 条合成 parse），保证无本地缓存时也能稳定复现 EvaluateSet 链路。
        var dataRoot = Path.Combine(Path.GetTempPath(), $"ae4-candidate-profile-{Guid.NewGuid():N}");
        try
        {
            FflogsSequenceImporter.WriteJsonl(
                Path.Combine(dataRoot, "reference", FflogsSequenceImporter.SequencesFileName),
                [Sequence()]);

            var observed = new List<BardConstraintProfile>();
            var evaluator = new PriorityTableEvaluator(
                dataRoot,
                PolicyAssembly.Default,
                BardConstraintProfile.Default,
                candidateProfile,
                inspect: host => observed.Add(host.ConstraintProfile));

            // 验收路径走 EvaluateSet：两侧档位在这里接错，CI 当场红。
            var eval = evaluator.EvaluateSet("reference", 1, "free", new PriorityTable(), threads: 1);

            Assert.Equal(2, observed.Count);
            Assert.Equal(BardConstraintProfile.Default, observed[0]);
            Assert.Equal(candidateProfile, observed[1]);
            Assert.Equal(1, eval.Eval.Copies);
        }
        finally
        {
            if (Directory.Exists(dataRoot))
                Directory.Delete(dataRoot, recursive: true);
        }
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
