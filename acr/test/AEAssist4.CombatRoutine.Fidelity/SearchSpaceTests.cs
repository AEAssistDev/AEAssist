using AEAssist.ACR.BardAI.Policy;

using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.BardAI.Trainer.Search;

using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// 自主搜索（`search run`）的数据面与守卫。
//
// 这里钉的是四件"错了会静默出数"的事：拼错的旋钮名必须报错而不是跳过、越界的值必须报错、
// 一个点只能改它命名的那个数（读回来再写回去必须还原同一个装配）、
// 以及"装配里没有这一项"必须记成跳过而不是 0。另外两条是命令行的硬门：封存集与未知开关。
public sealed class SearchSpaceTests
{
    private const string SpaceWithUnknownKnob = """
        {
          "schema": "bard-search-space-v1",
          "maxRounds": 2,
          "knobs": [ { "knob": "song-cut-lead-first", "values": [2000] } ]
        }
        """;

    private const string SpaceOutOfRange = """
        {
          "schema": "bard-search-space-v1",
          "maxRounds": 2,
          "knobs": [ { "knob": "song-cut-lead-first-ms", "values": [60000] } ]
        }
        """;

    private const string SpaceGood = """
        {
          "schema": "bard-search-space-v1",
          "maxRounds": 1,
          "knobs": [ { "knob": "apex-raging-remaining-ms", "values": [16000, 20000] } ]
        }
        """;

    // 拼错一个名字就整份拒绝：否则那一项会在每一轮被静默跳过，日志里只留下"什么都没涨"。
    [Fact]
    public void AnUnknownKnobNameIsRejectedInsteadOfSkipped()
    {
        var error = Assert.Throws<InvalidDataException>(() => SearchSpace.Parse(SpaceWithUnknownKnob, "test"));
        Assert.Contains("unknown knob", error.Message, StringComparison.Ordinal);
        Assert.Contains("song-cut-lead-first-ms", error.Message, StringComparison.Ordinal);
    }

    // 形状范围是加载期校验：歌 45 秒，写 60 秒是参数错，不是"收益不好"。
    [Fact]
    public void AValueOutsideTheShapeRangeIsRejectedAtLoadTime()
    {
        var error = Assert.Throws<InvalidDataException>(() => SearchSpace.Parse(SpaceOutOfRange, "test"));
        Assert.Contains("outside [0, 45000]", error.Message, StringComparison.Ordinal);
    }

    // 读 → 写必须还原同一个装配：否则"搜索第 0 步"就已经把冠军改成了别的东西。
    [Fact]
    public void APointReadFromAnAssemblyRebuildsItBitForBit()
    {
        var start = PolicyAssembly.Default;
        var point = SearchPoint.From(start, SearchKnobs.All, out var skipped);

        Assert.Empty(skipped);
        var rebuilt = point.Apply(start, "round-trip");
        Assert.Equal(start.Hash, rebuilt.Hash);
    }

    // 一个点只改它命名的那个数：其余字段逐位不变，指纹必然变。
    [Fact]
    public void APointTouchesOnlyTheKnobItNames()
    {
        var start = PolicyAssembly.Default;
        var point = SearchPoint.From(start, SearchKnobs.All, out _);
        var candidate = point.With(SearchKnob.ApexRagingRemainingMs, 20_000).Apply(start, "one-knob");

        Assert.NotEqual(start.Hash, candidate.Hash);
        Assert.Equal(20_000, candidate.Plan.ApexHold!.Value.RagingRemainingAtLeastMs);
        Assert.Equal(start.Plan.ApexHold!.Value.RagingCooldownBelowMs, candidate.Plan.ApexHold.Value.RagingCooldownBelowMs);
        Assert.Equal(start.Parameters.SongCutWeaveLeadMs, candidate.Parameters.SongCutWeaveLeadMs);
        Assert.Equal(start.Plan.SongAxis.Count, candidate.Plan.SongAxis.Count);
        for (var i = 0; i < start.Plan.SongAxis.Count; i++)
            Assert.Equal(start.Plan.SongAxis[i].CutLeadMs, candidate.Plan.SongAxis[i].CutLeadMs);
    }

    // 空排班没有绝峰箭暂缓：旋钮必须记成"跳过"，不许当成 0 参与搜索。
    [Fact]
    public void AKnobWithNoItemInTheAssemblyIsReportedNotTreatedAsZero()
    {
        var bare = PolicyAssembly.Default with { Plan = SchedulePlan.Empty };
        SearchPoint.From(bare, [SearchKnob.ApexRagingRemainingMs, SearchKnob.SongCutWeaveLeadMs], out var skipped);

        Assert.Single(skipped);
        Assert.Contains("apex-raging-remaining-ms", skipped[0], StringComparison.Ordinal);
    }

    // 封存集一旦被搜索看过就不再封存：命令行硬拒，退出码 2。
    [Fact]
    public void SearchingAHeldOutSetIsRefusedByTheCommandLine()
    {
        var space = WriteTemp(SpaceGood);
        try
        {
            var code = SearchCommand.Run(
            [
                "search", "run", $"--space={space}", "--generated-on=2026-11-19", "--fit=reference-102",
            ]);
            Assert.Equal(2, code);
        }
        finally
        {
            File.Delete(space);
        }
    }

    // 未知开关不许静默忽略（踩过 `eval scenario --json=` 被吃掉的坑）。
    [Fact]
    public void AnUnknownOptionIsRefusedByTheCommandLine()
    {
        var space = WriteTemp(SpaceGood);
        try
        {
            var code = SearchCommand.Run(
            [
                "search", "run", $"--space={space}", "--generated-on=2026-11-19", "--jsno=1",
            ]);
            Assert.Equal(2, code);
        }
        finally
        {
            File.Delete(space);
        }
    }

    // `--verify` 是事后核对，但它也只能碰开发集：封存集同样硬拒（那条只给最终验收整体消费一次）。
    [Fact]
    public void VerifyingASealedSetIsRefusedByTheCommandLine()
    {
        var space = WriteTemp(SpaceGood);
        try
        {
            var code = SearchCommand.Run(
            [
                "search", "run", $"--space={space}", "--generated-on=2026-11-19", "--verify=heldout-101",
            ]);
            Assert.Equal(2, code);
        }
        finally
        {
            File.Delete(space);
        }
    }

    // 核对集若与拟合 / 确认集撞车，就不再有"循环没读过"这层意义：直接拒。
    [Fact]
    public void VerifyingTheFitOrSelectSetIsRefusedByTheCommandLine()
    {
        var space = WriteTemp(SpaceGood);
        try
        {
            var sameAsFit = SearchCommand.Run(
            [
                "search", "run", $"--space={space}", "--generated-on=2026-11-19",
                "--fit=reference", "--verify=reference",
            ]);
            var sameAsSelect = SearchCommand.Run(
            [
                "search", "run", $"--space={space}", "--generated-on=2026-11-19",
                "--select=reference-101", "--verify=reference-101",
            ]);
            Assert.Equal(2, sameAsFit);
            Assert.Equal(2, sameAsSelect);
        }
        finally
        {
            File.Delete(space);
        }
    }

    private static string WriteTemp(string text)
    {
        var path = Path.Combine(Path.GetTempPath(), $"bard-search-space-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, text);
        return path;
    }
}
