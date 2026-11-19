using System.Linq;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using ActionRangeCheck = AEAssist4.Framework.MemApi.ActionRangeCheck;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine.Tests;

// The production host seam that actually rejected the songs: Freeze reads the real
// action catalog, Self declarations lock the target to the player, and ValidateLive
// runs CheckActionRange against that locked target. A range-0 self skill aimed at an
// enemy is answered OutOfRange (the game's 566). Reverting the declaration to Hostile
// keeps the enemy target and reproduces the rejection, so the test fails on regression.
public sealed class RealCatalogRangeGateTests
{
    private static readonly (string Key, uint Id)[] Songs =
    [
        ("wanderers-minuet", 3559u),
        ("mages-ballad", 114u),
        ("armys-paeon", 116u)
    ];

    private static CombatRoutineServiceFixture Fixture(ActionCatalog catalog)
    {
        var fixture = new CombatRoutineServiceFixture(
            CombatRoutineServiceFixture.DataIdOfA,
            catalog,
            CombatRoutineServiceStubs.ActionByTarget((id, target) =>
                Songs.Any(song => song.Id == id) && target.ObjectId != CombatRoutineServiceFixture.ActorId
                    ? ActionRangeCheck.OutOfRange
                    : ActionRangeCheck.Ok));
        fixture.SetEntities(
            CombatRoutineServiceFixture.Friendly(CombatRoutineServiceFixture.ActorId, CombatRoutineServiceFixture.DataIdOfA),
            CombatRoutineServiceFixture.Enemy(CombatRoutineServiceFixture.Slot, CombatRoutineServiceFixture.DataIdOfA));
        return fixture;
    }

    private static ActionCatalog HostileSongs() => new(BardActions.Entries.Select(entry =>
        Songs.Any(song => song.Id == entry.CanonicalId)
            ? entry with { TargetCompatibility = ActionTargetCompatibility.Hostile }
            : entry));

    private static ActionIntent SongAt(string key) => new(
        new(key),
        ContractActionKind.Ogcd,
        ActionLane.Ogcd,
        ActionTarget.ForObjectId(CombatRoutineServiceFixture.Slot),
        Source: "test");

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SelfDeclaredSongsPassTheProductionRangeGate(int index)
    {
        var (key, id) = Songs[index];
        var fixture = Fixture(BardActions.Catalog);
        var intent = SongAt(key);

        FrozenSubmission frozen = default;
        Assert.True(fixture.Execute(frame => frozen = ((IActionExecutionHost)fixture.Service).Freeze(intent, frame)).Published);

        Assert.Equal(ContractErrorCode.None, frozen.ErrorCode);
        Assert.True(frozen.Target.HasValue);
        Assert.Equal(CombatRoutineServiceFixture.ActorId, frozen.Target!.Value.ObjectId);
        Assert.Equal(ContractErrorCode.None,
            ((IActionExecutionHost)fixture.Service).ValidateLive(intent, id, frozen.Target.Value));
    }

    [Fact]
    public void HostileDeclaredSongsAreRejectedByTheProductionRangeGate()
    {
        var (key, id) = Songs[0];
        var fixture = Fixture(HostileSongs());
        var intent = SongAt(key);

        FrozenSubmission frozen = default;
        Assert.True(fixture.Execute(frame => frozen = ((IActionExecutionHost)fixture.Service).Freeze(intent, frame)).Published);

        Assert.Equal(ContractErrorCode.None, frozen.ErrorCode);
        Assert.True(frozen.Target.HasValue);
        Assert.Equal(CombatRoutineServiceFixture.Slot, frozen.Target!.Value.ObjectId);
        Assert.Equal(ContractErrorCode.OutOfRange,
            ((IActionExecutionHost)fixture.Service).ValidateLive(intent, id, frozen.Target.Value));
    }
}
