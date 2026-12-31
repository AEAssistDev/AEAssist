using AEAssist4.Framework.MemApi;
using FFXIVClientStructs.FFXIV.Client.Game;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Hosting;

public sealed class DutyGearCandidateTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("none")]
    [InlineData("busy")]
    [InlineData("unavailable")]
    [InlineData("0|1|11|34815|0|0|550|0")]
    [InlineData("0|35|11|34815|0|0|550")]
    [InlineData("0|1|11|1034815|34815|500|550")]
    [InlineData("0|1|13|34815|0|0|550")]
    [InlineData("0|1|5|34815|0|0|550")]
    [InlineData("0|1|11|34815|34816|550|550")]
    [InlineData("0|1|11|34815|0|550|600")]
    [InlineData("0|1|11|2000010|0|0|600")]
    [InlineData("0|-1|11|34815|0|0|550")]
    public void RejectAmbiguousMoves(string? response) =>
        Assert.False(DutyGearCandidate.TryParse(response, out _));

    [Fact]
    public void OnlyTheMatchingArmoryPageOrMainBagsAreAllowed()
    {
        foreach (var page in new[] { InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3,
                     InventoryType.Inventory4, InventoryType.ArmoryRings })
            Assert.True(DutyGearCandidate.TryParse($"{(int)page}|4|11|34815|0|0|550", out _));
        foreach (var page in new[] { InventoryType.EquippedItems, InventoryType.ArmoryHead, InventoryType.ArmoryEar,
                     InventoryType.ArmoryMainHand, InventoryType.ArmoryBody })
            Assert.False(DutyGearCandidate.TryParse($"{(int)page}|4|11|34815|0|0|550", out _));
    }

    [Fact]
    public void DoubleCheckBothRingSlotsAndRejectStaleItemOrQuality()
    {
        var current = new GearPiece[14];
        current[0] = new(200, 600);
        current[11] = new(34815, 550, true);
        current[12] = new(301, 500);
        var expected = new GearPiece[14];
        Assert.True(DutyGearCandidate.TryParse("3|34|12|1034815|301|500|550", out var move));
        Assert.False(move.Fits(12, current, true));
        Assert.False(move.Fits(11, current, false));
        Assert.True(move.Fits(12, current, false));
        Assert.False(move.Propose(current, new(34815, 550), expected));
        Assert.False(move.Propose(current, new(34815, 500, true), expected));
        Assert.True(move.Propose(current, new(34815, 550, true), expected));
        Assert.Equal(expected[11], expected[12]);
        Assert.Equal(301u, current[12].ItemId);
        current[12] = new(302, 500);
        Assert.False(move.Fits(12, current, false));
    }

    [Fact]
    public void NeverDropOffHandForTwoHandedWeapon()
    {
        var current = new GearPiece[14];
        current[0] = new(200, 600);
        Assert.True(DutyGearCandidate.TryParse("0|0|0|201|200|600|650", out var move));
        Assert.True(move.Fits(13, current, false));
        current[1] = new(300, 600);
        Assert.False(move.Fits(13, current, false));
        Assert.True(move.Fits(1, current, false));
    }
}
