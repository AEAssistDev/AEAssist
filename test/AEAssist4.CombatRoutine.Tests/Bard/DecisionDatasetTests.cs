using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// D1/D2（`docs/archive/plans/2026-10-25-bard-ai-rebuild-program.md` §D1/§D2）的四条硬性质：
//
//   1. 划分完整性：每一发可执行的日志 GCD 施法恰好是一条决策点或一条例外，且世界接受的发数
//      等于 `humanApplied` 的决策点数；
//   2. 确定性：同一份合成 parse 两跑的 JSONL 逐字节相同，候选面顺序确定；
//   3. JSONL 的键序固定（下游按名字读，不做位置假设），且不含墙钟；
//   4. `SampleIndices`（10 帧复核 / 后悔抽样）覆盖首尾、不重复、同样的 n 给同样的下标。
//
// 端到端用 20 秒的合成 parse（几百毫秒跑完），不读 `artifacts/`（gitignored）。
public class DecisionDatasetTests
{
    private static readonly float[] Prior = BardTuning.Prior.ToWeights();

    // 20 秒的合成 parse：4 个 GCD + 1 个 oGCD，全部在世界技能表里。
    private static FflogsReferenceSequence SyntheticParse() => new()
    {
        Rank = 1,
        Player = "fixture",
        Server = "fixture",
        ReportId = "fixture",
        FightId = 1,
        BardActorId = 1,
        BossActorId = 2,
        DurationMs = 20_000,
        Kill = true,
        Actions =
        [
            Row(500, 7407, "gcd"),
            Row(3_000, 7406, "gcd"),
            Row(3_500, 118, "ogcd"),
            Row(5_500, 16495, "gcd"),
            Row(8_000, 7407, "gcd"),
            Row(10_500, 16495, "gcd"),
        ],
    };

    private static FflogsReferenceSequence.ActionRow Row(long t, long id, string kind) => new()
    {
        T = t,
        Id = id,
        Kind = kind,
        Mapped = true,
        Target = kind == "gcd" ? "boss" : "self",
    };

    private static FightDecisionReading RunSynthetic()
    {
        var reading = DecisionDatasetRunner.RunParse(0, SyntheticParse(), FightSchedule.Free, Prior, stepMs: 100);
        return new FightDecisionReading("fixture", "free", [reading]);
    }

    // ---------------------------------------------------------------- 划分完整性

    [Fact]
    public void EveryExecutableGcdCastIsExactlyOneDecisionPointOrOneException()
    {
        var fight = RunSynthetic();
        var parse = fight.Parses[0];
        Assert.True(parse.ExecutableGcdCasts > 0, "the fixture must contain executable GCD casts");
        Assert.Equal(
            parse.ExecutableGcdCasts,
            parse.DecidableCycles + parse.Exceptions.Count);
        Assert.True(parse.PartitionOk);
        Assert.True(parse.WorldAgrees, "world-accepted GCDs must equal the humanApplied decision points");
        Assert.Equal(parse.AppliedCycles, parse.WorldAcceptedGcds);
        Assert.Equal(parse.WorldAcceptedGcds, parse.WorldGcdSubmissions);
        Assert.NotEmpty(parse.Points);
        foreach (var point in parse.Points)
        {
            Assert.True(point.AtMs >= point.LogAtMs, "the replay can never submit a cast before its log time");
            Assert.NotEmpty(point.Probe.Candidates);
            Assert.NotNull(point.Probe.Argmax);
        }
    }

    // ---------------------------------------------------------------- 确定性

    [Fact]
    public void TwoRunsOfTheSameParseProduceByteIdenticalJsonl()
    {
        var first = RunSynthetic();
        var second = RunSynthetic();
        var firstJsonl = DecisionJson.WriteDataset(first);
        var secondJsonl = DecisionJson.WriteDataset(second);
        Assert.Equal(firstJsonl, secondJsonl);
        Assert.NotEmpty(firstJsonl.Split('\n', StringSplitOptions.RemoveEmptyEntries));

        // 候选面顺序：分数降序、平手按动作序号升序（与 `BardPolicy.Select` 的扫描顺序一致）。
        foreach (var point in first.Parses[0].Points)
        {
            var candidates = point.Probe.Candidates;
            for (var index = 1; index < candidates.Count; index++)
            {
                var previous = candidates[index - 1];
                var current = candidates[index];
                Assert.True(
                    previous.Score > current.Score
                    || (previous.Score == current.Score && (int)previous.Action < (int)current.Action),
                    "candidate order must be score-desc, then action-index-asc");
            }
        }
    }

    // ---------------------------------------------------------------- JSONL 形状

    [Fact]
    public void DecisionLineHasAFixedKeyOrder()
    {
        var fight = RunSynthetic();
        var point = fight.Parses[0].Points[0];
        var line = DecisionJson.DecisionLine(fight, point);
        Assert.Equal(
            [
                "schema", "set", "fight", "p", "rank", "report", "fid", "i", "t", "logT", "lagMs", "window",
                "state", "cands", "chosen", "chosenScore", "argmax", "argmaxScore", "human", "humanId",
                "humanRank", "humanInCands", "humanApplied", "humanRejection", "agree",
            ],
            line.Select(static pair => pair.Key).ToArray());
        Assert.Equal(DecisionJson.Schema, (string?)line["schema"]);
        Assert.Equal(point.AtMs - point.LogAtMs, (long)line["lagMs"]!);
        Assert.Equal(point.Probe.Chosen == point.Human, (bool)line["agree"]!);

        // 两跑同一帧的整行逐字节相同（状态 / 候选 / 选择都是纯值）。
        var again = DecisionJson.DecisionLine(RunSynthetic(), point);
        Assert.Equal(line.ToJsonString(), again.ToJsonString());
    }

    // ---------------------------------------------------------------- 抽样

    [Fact]
    public void SampleIndicesCoversBothEndsWithoutDuplicates()
    {
        Assert.Equal([0, 1, 2], DecisionsCommand.SampleIndices(3, 10));
        Assert.Empty(DecisionsCommand.SampleIndices(0, 10));
        foreach (var count in new[] { 11, 60, 1_000, 11_720 })
        {
            var indices = DecisionsCommand.SampleIndices(count, 10);
            Assert.Equal(10, indices.Length);
            Assert.Equal(0, indices[0]);
            Assert.Equal(count - 1, indices[^1]);
            Assert.Equal(indices.Length, indices.Distinct().Count());
            Assert.Equal(indices, DecisionsCommand.SampleIndices(count, 10));
            for (var index = 1; index < indices.Length; index++)
                Assert.True(indices[index] > indices[index - 1], "sample indices must be ascending");
        }
    }

    // ---------------------------------------------------------------- 续跑（D2）

    [Fact]
    public void ContinuationFromAReplayedStateForcesTheCandidateAndStaysReadOnly()
    {
        var fight = RunSynthetic();
        var parse = fight.Parses[0];
        // 取**第一处不一致**的点，不是第一处有选择的点。W2 之后 owner 的起手与 fixture 的人
        // 在前两拍已经一致（鸣神箭、烈毒咬箭都选对），若仍取"第一处有选择"，这条用例会退化成
        // "跑一个双方都同意的点、然后断言有后悔"，那是自相矛盾。判据（不一致才产生后悔）不变，
        // 改的只是挑点的方式。
        var point = parse.Points.First(static candidate => candidate.Probe.Chosen is not null && candidate.Probe.Chosen != candidate.Human);
        var report = DecisionRegret.Run(
            new FightDecisionReading("fixture", "free", [parse with
            {
                // 只留这一个点，避免测试把整条合成 parse 的每个不一致都跑一遍。
                Points = [point],
            }]),
            FightSchedule.Free,
            Prior,
            perParse: 1,
            stepMs: 100,
            workers: 1);
        Assert.Equal(1, report.Selected);
        Assert.Equal(1, report.Candidates);
        if (report.Decisions.Count == 0)
        {
            // 同一动作（策略与人类都选它）没有后悔：抽样只取不一致的点，所以这里本来就不该有候选；
            // 走到这里说明 fixture 的人/我选择一致，测试的意图是"不伪造后悔"，不是失败。
            Assert.True(point.Probe.Chosen == point.Human);
            return;
        }

        var decision = report.Decisions[0];
        Assert.NotEqual(decision.Ours, decision.Human);
        Assert.True(double.IsFinite(decision.Regret));
        Assert.Equal(decision.HumanQ - decision.OurQ, decision.Regret, 6);
    }
}
