using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// P2-b 标签数据集门禁：逐字节可复现、括号判定手算、最优候选与 regret 手算。
/// 合成 parse 与 <see cref="LearnedCeilingTests"/> 同形，只写临时目录，不读 artifacts 真实缓存。
/// </summary>
public sealed class LearnedLabelDatasetTests
{
    static LearnedLabelDatasetTests() => TrainingWorld.Configure(allowResearch: true);

    /// <summary>同种子两次生成的 JSONL 逐字节相等（小 parse、小状态数，控制时长）。</summary>
    [Fact]
    public void SameSeedTwiceProducesByteEqualJsonl()
    {
        var root = Path.Combine(Path.GetTempPath(), "p2labels-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var parse = SyntheticParse();
            var first = Path.Combine(root, "first.jsonl");
            var second = Path.Combine(root, "second.jsonl");
            LearnedLabelDataset.Write(first, LearnedLabelEvaluator.Evaluate(parse, "reference", 0, statesPerParse: 3, seeds: 2));
            LearnedLabelDataset.Write(second, LearnedLabelEvaluator.Evaluate(parse, "reference", 0, statesPerParse: 3, seeds: 2));

            var firstBytes = File.ReadAllBytes(first);
            Assert.NotEmpty(firstBytes);
            Assert.Equal(firstBytes, File.ReadAllBytes(second));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// 未读字段元信息：JSONL 每行都有 <c>unreadFields</c> 数组；内容与内存行的 <see cref="LearnedLabelRow.UnreadFields"/> 逐项一致；
    /// 心神风无动作声明，任何切点的快照都必须登记 MindWindCharge 未读，因此每行数组非空且含该项。
    /// </summary>
    [Fact]
    public void JsonlCarriesUnreadFieldsThatMatchTheSnapshot()
    {
        var root = Path.Combine(Path.GetTempPath(), "p2unread-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var rows = LearnedLabelEvaluator.Evaluate(SyntheticParse(), "reference", 0, statesPerParse: 3, seeds: 2);
            Assert.NotEmpty(rows);
            var path = Path.Combine(root, "unread.jsonl");
            LearnedLabelDataset.Write(path, rows);

            var lines = File.ReadAllLines(path);
            Assert.Equal(rows.Count, lines.Length);
            for (var index = 0; index < lines.Length; index++)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(lines[index]);
                Assert.True(doc.RootElement.TryGetProperty("unreadFields", out var field));
                Assert.Equal(System.Text.Json.JsonValueKind.Array, field.ValueKind);
                var written = field.EnumerateArray().Select(e => e.GetString()).ToArray();
                Assert.Equal(rows[index].UnreadFields.ToArray(), written);
                Assert.Contains(written, f => f is not null && f.StartsWith("MindWindCharge", StringComparison.Ordinal));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// 括号手算：候选 0（参考）伤害 100、无遗留；候选 1 伤害 90、SV 100（= 1 单位）。
    /// 0 估值下参考胜（100 > 90）；1× 下单位 = 90/1 = 90，候选 1 得 90 + 90 = 180 > 100，排序翻转 → 丢弃。
    /// 另一个保留例：候选 1 伤害 120、无遗留，两种估值下都胜 → 保留。
    /// </summary>
    [Fact]
    public void BracketDisagreementIsDiscardedAndAgreementIsKept()
    {
        var disagree = LearnedLabelBracketJudge.Evaluate(
            [
                [new LearnedLabelRolloutOutcome(100d, 0, 0)],
                [new LearnedLabelRolloutOutcome(90d, 100, 0)],
            ],
            gcdCount: 1d);
        Assert.Equal(LearnedLabelBracketStatus.BracketDisagree, disagree.Status);
        Assert.Equal(100d, disagree.Value0[0]);
        Assert.Equal(90d, disagree.Value0[1]);
        Assert.Equal(180d, disagree.Value1[1]);

        var agree = LearnedLabelBracketJudge.Evaluate(
            [
                [new LearnedLabelRolloutOutcome(100d, 0, 0)],
                [new LearnedLabelRolloutOutcome(120d, 0, 0)],
            ],
            gcdCount: 1d);
        Assert.Equal(LearnedLabelBracketStatus.Kept, agree.Status);
    }

    /// <summary>
    /// 最优与 regret 手算：参考 [100,100]（均值 100）；候选 1 [120,140]（均值 130）；候选 2 [110,110]（均值 110）。
    /// 最优下标 1，regret 向量 [0, 30, 10]，最优 regret = 30。
    /// </summary>
    [Fact]
    public void BestIndexAndRegretMatchHandComputation()
    {
        IReadOnlyList<IReadOnlyList<double>> values =
        [
            new double[] { 100d, 100d },
            new double[] { 120d, 140d },
            new double[] { 110d, 110d },
        ];

        var regret = LearnedLabelRegretVector.Of(values);
        Assert.Equal([0d, 30d, 10d], regret);

        var summary = LearnedCeilingRegretCalculator.Compute(values);
        Assert.Equal(1, summary.BestCandidateIndex);
        Assert.Equal(30d, summary.Regret, precision: 9);
        Assert.Equal(regret[summary.BestCandidateIndex], summary.Regret, precision: 9);
    }

    private static FflogsReferenceSequence SyntheticParse()
    {
        // 与 LearnedCeilingTests 同形：12 个 GCD 决策位（间隔 2 500 ms），混入窗起点、IJ、歌与 DoT。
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
            Rank = 1,
            Player = "Synthetic",
            Server = "Test",
            ReportId = "SYNTHLABEL",
            FightId = 1,
            BardActorId = 1,
            ADps = 0,
            RDps = 0,
            DurationMs = 1_000 + ids.Length * 2_500L + 10_000,
            Actions = rows,
        };
    }
}
