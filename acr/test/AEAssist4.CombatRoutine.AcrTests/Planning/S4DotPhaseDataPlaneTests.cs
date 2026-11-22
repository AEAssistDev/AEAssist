using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Training;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

// 门 1 数据面只读探针：核对 EpisodeTrace 与 ICombatFrame.Statuses 各自能判什么、判不了什么。
// 本文件不接任何决策接线，不实现宿主决策，只构造帧与轨迹后读数据。
public sealed class S4DotPhaseDataPlaneTests(ITestOutputHelper output)
{
    static S4DotPhaseDataPlaneTests() => TrainingWorld.Configure(allowResearch: true);

    private const ulong PlayerId = 1;
    private const ulong TargetId = 7;
    private const ulong OtherSourceId = 2;
    private const long OneGcdMs = 2_500;

    private static PlayerSnapshot Player => new(PlayerId, null, null, null, null, null, null, null, null);

    // 帧面判据：两条 DoT 的剩余时长差。这是门 1 第三条要的直接量。
    private static bool RemainingTimesAligned(long? caustic, long? storm)
        => caustic is { } c && storm is { } s && Math.Abs(c - s) <= OneGcdMs;

    [Theory]
    [InlineData(30_000, 30_000, true)]  // 同相
    [InlineData(44_988, 35_316, false)] // 真机错相 9672ms
    public void FrameStatusesCarryBothDotRemainingTimesWithOwnerFilter(long causticMs, long stormMs, bool expectAligned)
    {
        StatusSnapshot[] statuses =
        [
            new(TargetId, BardStatusIds.CausticBite, PlayerId, causticMs, 1),
            new(TargetId, BardStatusIds.Stormbite, PlayerId, stormMs, 1),
            new(TargetId, BardStatusIds.CausticBite, OtherSourceId, 9_999, 1), // 别人施加的同键干扰
        ];
        var frame = default(CombatFrame) with { Player = Player, Statuses = statuses };

        var caustic = FrameQuery.OwnedStatusRemaining(frame, TargetId, BardStatusIds.CausticBite);
        var storm = FrameQuery.OwnedStatusRemaining(frame, TargetId, BardStatusIds.Stormbite);

        Assert.Equal(causticMs, caustic);
        Assert.Equal(stormMs, storm);
        Assert.Equal(expectAligned, RemainingTimesAligned(caustic, storm));
        output.WriteLine($"caustic={caustic} storm={storm} diff={Math.Abs(causticMs - stormMs)} aligned={expectAligned}");
    }

    [Fact]
    public void PublishedFramesExposeDotRemainingTimesWithoutAPolicyOrKpiSampler()
    {
        var world = TrainingWorld.Create();
        world.SetStatuses(
        [
            new StatusSnapshot(TrainingWorld.MainTargetObjectId, BardStatusIds.CausticBite, TrainingWorld.PartyMemberObjectId, 30_000, 1),
            new StatusSnapshot(TrainingWorld.MainTargetObjectId, BardStatusIds.Stormbite, TrainingWorld.PartyMemberObjectId, 20_000, 1),
        ]);
        var host = new HarnessRotation([], _ => ResolverResult.NoDecision);
        var pump = new WorldFramePump(world, host);
        var samples = new List<(long Caustic, long Storm)>();

        pump.Run(300, 100, 1, onFrame: frame =>
        {
            var caustic = FrameQuery.OwnedStatusRemaining(frame, TrainingWorld.MainTargetObjectId, BardStatusIds.CausticBite);
            var storm = FrameQuery.OwnedStatusRemaining(frame, TrainingWorld.MainTargetObjectId, BardStatusIds.Stormbite);
            if (caustic is { } c && storm is { } s) samples.Add((c, s));
        });

        Assert.NotEmpty(samples);
        Assert.All(samples, sample =>
        {
            Assert.Equal(10_000L, sample.Caustic - sample.Storm);
            Assert.True(sample.Caustic < 30_000, "the published remaining time must follow the world clock");
        });
        output.WriteLine($"frames={samples.Count} first=({samples[0].Caustic},{samples[0].Storm}) diff={samples[0].Caustic - samples[0].Storm}");
    }
}
