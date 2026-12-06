using AEAssist.ACR.BardAI.Policy;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 应对轴的运行期索引与翻译：守两件事——「按副本轴内容哈希命中，不按 id 猜」与
/// 「应对轴翻出来的排班与出厂排班逐项相同」（后者证明这一层没有偷偷改语义）。
/// </summary>
public sealed class BardResponseStoreTests
{
    private static readonly TimelineSchedule Schedule = new(
        384_023,
        [new TimelineSegment(120_000, 126_000, TimelineWindowFlags.Untargetable)],
        [],
        [new TimelineTarget("boss", 4321, TimelineTargetRole.Focus, 0, null, [])],
        [new TimelineBurstWindow(5200, 25100, TimelineBurstMode.Allowed)]);

    [Fact]
    public void TheStoreResolvesByScheduleContentNotByFightId()
    {
        var hash = BardResponseHash.Of(Schedule);
        var store = new BardResponseStore([Response(hash, "lindwurm")]);

        Assert.True(store.TryResolve(Schedule, out var hit, out var miss));
        Assert.Equal(BardResponseMiss.None, miss);
        Assert.Equal("lindwurm", hit?.FightId);

        var otherFight = new TimelineSchedule(
            384_023,
            [new TimelineSegment(120_000, 127_000, TimelineWindowFlags.Untargetable)],
            [],
            [new TimelineTarget("boss", 4321, TimelineTargetRole.Focus, 0, null, [])],
            []);
        Assert.False(store.TryResolve(otherFight, out _, out miss));
        Assert.Equal(BardResponseMiss.HashMismatch, miss);
    }

    [Fact]
    public void AMissingScheduleAndAnEmptyStoreEachReportTheirOwnReason()
    {
        Assert.False(BardResponseStore.Empty.TryResolve(null, out _, out var miss));
        Assert.Equal(BardResponseMiss.NoSchedule, miss);

        Assert.False(BardResponseStore.Empty.TryResolve(Schedule, out _, out miss));
        Assert.Equal(BardResponseMiss.NoResponse, miss);
    }

    [Fact]
    public void TwoResponsesClaimingTheSameHashAreBothRefused()
    {
        var hash = BardResponseHash.Of(Schedule);
        var store = new BardResponseStore([Response(hash, "first"), Response(hash, "second", cutLeadMs: 1_500)]);

        Assert.False(store.TryResolve(Schedule, out _, out var miss));
        Assert.Equal(BardResponseMiss.Duplicate, miss);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void TheMapperReproducesTheFactoryScheduleStepByStep()
    {
        var hash = BardResponseHash.Of(Schedule);
        var response = Response(hash, "lindwurm");

        Assert.True(BardResponseMapper.TryMap(response, out var plan, out var parameters, out var reason), reason);

        Assert.Equal(SchedulePlan.Default.SongAxis, plan.SongAxis);
        Assert.Equal(SchedulePlan.Default.BurstHead, plan.BurstHead);
        Assert.Equal(SchedulePlan.Default.ApexHold, plan.ApexHold);
        Assert.Equal(SchedulePlan.Default.BurstHeadHold, plan.BurstHeadHold);
        Assert.Equal(BardPolicyParameters.Default.SongCutWeaveLeadMs, parameters.SongCutWeaveLeadMs);
        Assert.Equal(BardPolicyParameters.Default.BurstStepSkipGraceMs, parameters.BurstStepSkipGraceMs);
    }

    [Fact]
    public void AnUnknownActionNameFailsTheWholeMappingInsteadOfSkippingOneStep()
    {
        var hash = BardResponseHash.Of(Schedule);
        var response = Response(hash, "lindwurm", headAction: "raging-strike");

        Assert.False(BardResponseMapper.TryMap(response, out _, out _, out var reason));
        Assert.Contains("raging-strike", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadingADirectorySkipsBrokenFilesAndKeepsTheGoodOnes()
    {
        var directory = Path.Combine(Path.GetTempPath(), "bard-response-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "broken.json"), "{ not json");
            File.WriteAllText(Path.Combine(directory, "unknown.json"),
                """
                { "schemaVersion": 1, "fightId": "x", "scheduleHash": "aaaaaaaaaaaaaaaa", "lengthMs": 1000,
                  "burstWindows": [], "songAxis": [], "burstHead": [], "apexHold": null, "burstHeadHold": [],
                  "dotPhaseBlacklist": [], "parameters": { "songCutWeaveLeadMs": 800, "burstStepSkipGraceMs": 5000 },
                  "solver": { "name": "t", "generatedOn": "2026-11-19", "budget": 1, "fitSet": "a", "selectSet": "b", "verifySet": "c" },
                  "burstWindow": [] }
                """);

            var store = BardResponseStore.FromDirectory(directory, out var errors);

            Assert.Equal(0, store.Count);
            Assert.Equal(2, errors.Count);
            Assert.Contains(errors, error => error.Contains("broken.json", StringComparison.Ordinal));
            Assert.Contains(errors, error => error.Contains("unknown field 'burstWindow'", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static BardResponse Response(
        string hash,
        string fightId,
        int cutLeadMs = 2_000,
        string headAction = "raging-strikes") => new(
            1,
            fightId,
            hash,
            384_023,
            [new BardResponseWindow(5200, 25100)],
            [
                new BardResponseSongStep("wanderers-minuet", cutLeadMs),
                new BardResponseSongStep("mages-ballad", 2_000),
                new BardResponseSongStep("armys-paeon", 11_000)
            ],
            [
                new BardResponseBurstHeadStep(headAction, 0, null),
                new BardResponseBurstHeadStep("battle-voice", 1, null),
                new BardResponseBurstHeadStep("radiant-finale", 1, null),
                new BardResponseBurstHeadStep("barrage", 3, null)
            ],
            new BardResponseApexHold(8_000, 12_000),
            [3_560],
            [],
            new BardResponseParameters(800, 5_000),
            new BardResponseSolver("test", "2026-11-19", 1, "reference", "reference-101", "reference-102"));
}
