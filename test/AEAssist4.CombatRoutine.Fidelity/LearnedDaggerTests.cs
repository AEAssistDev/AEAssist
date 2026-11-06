using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.BardAI.Trainer.Policy;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// P2-d 一轮 DAgger 门禁：(a) 同种子两次「探索 → 打标 → 聚合」得到的 JSONL 逐字节相等（小子集，控制在 60 s 内）；
/// (b) 聚合不接受留出集 reference-102，且聚合行的来源集只含训练集。合成 parse 只写临时目录，不读 artifacts 真实缓存。
/// </summary>
public sealed class LearnedDaggerTests
{
    static LearnedDaggerTests() => TrainingWorld.Configure(allowResearch: true);

    /// <summary>同种子两次一轮（reference + reference-101 两集、小子集）聚合后的 JSONL 逐字节相等。</summary>
    [Fact]
    public void SameSeedTwoRoundsAggregateToByteEqualJsonl()
    {
        var root = Path.Combine(Path.GetTempPath(), "p2dagger-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var parses = new[] { SyntheticParse(1), SyntheticParse(2) };
            var options = new LearnedDaggerRoundOptions(StatesPerParse: 3, Seeds: 2, EpsilonPercent: 10);

            // 词表与初始模型由同一份合成标签确定（与 P2-d 基线同规则：词表来自训练标签，模型用固定种子）。
            var seedRows = LearnedLabelEvaluator.Evaluate(parses[0], "reference", 0, statesPerParse: 3, seeds: 2);
            var vocabulary = LearnedPolicyCandidateVocabulary.FromRows(seedRows);
            Assert.True(vocabulary.Count > 0);

            var first = RoundAggregateBytes(root, "first", parses, vocabulary, options);
            var second = RoundAggregateBytes(root, "second", parses, vocabulary, options);

            Assert.NotEmpty(first);
            Assert.Equal(first, second);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>留出集 reference-102 不能进入聚合；训练集以外的集名直接抛 <see cref="ArgumentException"/>，聚合输出的每行来源集都是训练集之一。</summary>
    [Fact]
    public void AggregationRejectsHeldOutSetAndKeepsOnlyTrainingSources()
    {
        var parse = SyntheticParse(1);
        var rows = LearnedLabelEvaluator.Evaluate(parse, "reference", 0, statesPerParse: 3, seeds: 2);
        var kept = rows.Where(row => row.Bracket == LearnedLabelBracketStatus.Kept).ToList();

        var held = Assert.Throws<ArgumentException>(() =>
            LearnedDaggerAggregator.Aggregate([(LearnedPolicyConstants.HeldOutSet, (IReadOnlyList<LearnedLabelRow>)kept)]));
        Assert.Contains(LearnedPolicyConstants.HeldOutSet, held.Message, StringComparison.Ordinal);

        var nonTraining = Assert.Throws<ArgumentException>(() =>
            LearnedDaggerAggregator.Aggregate([("reference-999", (IReadOnlyList<LearnedLabelRow>)kept)]));
        Assert.Contains("reference-999", nonTraining.Message, StringComparison.Ordinal);

        var aggregated = LearnedDaggerAggregator.Aggregate(
            [("reference", (IReadOnlyList<LearnedLabelRow>)kept), ("reference-101", Array.Empty<LearnedLabelRow>())]);
        Assert.Equal(kept.Count, aggregated.Count);
        Assert.All(aggregated, row => Assert.Contains(row.Sample.Set, LearnedPolicyConstants.TrainSets));
        Assert.DoesNotContain(aggregated, row => row.Sample.Set == LearnedPolicyConstants.HeldOutSet);
    }

    // 一轮：探索 → 打标 → 只留 Kept 聚合 → 逐行写 JSONL，返回字节。两次运行的输入与种子完全相同。
    private static byte[] RoundAggregateBytes(
        string root,
        string tag,
        IReadOnlyList<FflogsReferenceSequence> parses,
        LearnedPolicyCandidateVocabulary vocabulary,
        LearnedDaggerRoundOptions options)
    {
        var model = new LearnedPolicyModel(vocabulary.Count, LearnedDaggerConstants.BaseSeed);
        var sources = new List<(string Set, IReadOnlyList<LearnedLabelRow> KeptRows)>();
        var setIndex = 0;
        foreach (var set in LearnedPolicyConstants.TrainSets)
        {
            var run = LearnedDaggerSetRunner.Run(set, setIndex++, parses, model, vocabulary, options);
            sources.Add((set, run.Rows.Where(row => row.Bracket == LearnedLabelBracketStatus.Kept).ToList()));
        }

        var aggregated = LearnedDaggerAggregator.Aggregate(sources);
        var path = Path.Combine(root, tag + ".jsonl");
        LearnedLabelDataset.Write(path, aggregated);
        return File.ReadAllBytes(path);
    }

    // 合成 parse：与 LearnedLabelDatasetTests 同形（GCD 决策位 + 窗起点 + 歌 + DoT 施加），rank 决定 CRN 种子家族。
    private static FflogsReferenceSequence SyntheticParse(int rank)
    {
        uint[] ids = [7406, 7407, 97, 3560, 98, 114, 7406, 97, 7407, 3560, 98, 97];
        var rows = new List<FflogsReferenceSequence.ActionRow>();
        for (var index = 0; index < ids.Length; index++)
        {
            rows.Add(new FflogsReferenceSequence.ActionRow
            {
                T = 1_000 + index * 2_500L,
                Id = ids[index],
                Name = string.Empty,
                Kind = "gcd",
                Mapped = true,
                Target = index % 4 == 3 ? "boss2" : "boss",
            });
        }

        rows.Add(new FflogsReferenceSequence.ActionRow
        {
            T = 2_000,
            Id = 101,
            Name = string.Empty,
            Kind = "ogcd",
            Mapped = true,
            Target = "self",
        });

        return new FflogsReferenceSequence
        {
            Rank = rank,
            Player = "Synthetic",
            Server = "Test",
            ReportId = "SYNTHDAGGER",
            FightId = rank,
            BardActorId = 1,
            ADps = 0,
            RDps = 0,
            DurationMs = 1_000 + ids.Length * 2_500L + 10_000,
            Actions = rows,
        };
    }
}
