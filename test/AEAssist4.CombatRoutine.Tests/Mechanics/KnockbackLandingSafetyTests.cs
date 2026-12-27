using System.Numerics;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>位移技仅在击退结算时检查起飞点，避免把击退前的安全站位换成出界落点。</summary>
public sealed class KnockbackLandingSafetyTests
{
    private static readonly ArenaBounds Arena = ArenaBounds.CreateRect(new(100f, 100f), 20f, 15f, playerEdgeInsetYalms: 0.5f);
    private static readonly WalkableDomain Domain = WalkableDomain.FromArena(Arena);

    private static HazardPrimitive Ruinfall(float impactSec) =>
        KnockbackPreImage.CreateDirectional(Vector2.UnitY, 21f, impactSec).ToHazardPrimitive(in Arena);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void RuinfallRejectsReturnOutsideArenaEvenWhenOrdinaryHazardsAreClear(bool blink, bool future)
    {
        // 1195 实测两次位置，后一点为击退命中时采样，并非精确的魔纹中心。
        var start = new Vector2(105.891f, 92.444f);
        var atHit = new Vector2(105.891f, 95.842f);
        var kb = Ruinfall(501.747f);
        Assert.True(kb.SignedDistanceAt(start, kb.StartSec) > 0.25f);
        Assert.Equal(-2.342f, kb.SignedDistanceAt(atHit, kb.StartSec), 3);
        ReadOnlySpan<HazardPrimitive> one = [kb];
        Assert.False(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in Domain, future ? default : one, future ? one : default, start, atHit,
            501.315f, 502.815f, 0.25f, isBlink: blink, allowStrictSurvivalProgress: true));
    }

    [Theory]
    [InlineData(88.959f, true)]
    [InlineData(92.226f, true)]
    [InlineData(93.2f, true)]
    [InlineData(93.4f, false)]
    [InlineData(95.842f, false)]
    public void RuinfallChecksTheEffectiveInsetAndMargin(float launchZ, bool expected)
    {
        Assert.Equal(expected, WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in Domain, [Ruinfall(10.6f)], [], new(105f, 89f), new(105f, launchZ),
            10f, 11.5f, 0.25f));
    }

    [Fact]
    public void StationCenterRemainsUnsafeEvenIfImpactPrecedesTheSlide()
    {
        // 实测最后 8 毫秒还来不及滑出起飞安全区。回纹还需单独复核固定的魔纹中心。
        var start = new Vector2(105.891f, 92.444f);
        var anchor = new Vector2(105.891f, 95.842f);
        ReadOnlySpan<HazardPrimitive> hazards = [Ruinfall(10.008f)];
        Assert.True(WorldHintsAndEdgeLogSystem.IsKnockbackLaunchSafe(hazards, start, anchor, 10f, 11.5f, 0.25f));
        Assert.False(WorldHintsAndEdgeLogSystem.IsKnockbackLaunchSafe(hazards, anchor, anchor, 10f, 11.5f, 0.25f));
    }

    [Fact]
    public void ASlideMustReachTheSafePartOfItsPathBeforeImpact()
    {
        var from = new Vector2(100f, 102f);
        var to = new Vector2(100f, 88f);
        Assert.False(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in Domain, [Ruinfall(10.15f)], [], from, to, 10f, 11.5f, 0.25f));
        Assert.True(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in Domain, [Ruinfall(10.45f)], [], from, to, 10f, 11.5f, 0.25f));
        Assert.True(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in Domain, [Ruinfall(10.15f)], [], from, to, 10f, 11.5f, 0.25f, isBlink: true));
    }

    [Fact]
    public void EarlySnapshotAvoidsOverestimatingSlideProgress()
    {
        var from = new Vector2(100f, 102f);
        var to = new Vector2(100f, 88f);
        Assert.False(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in Domain, [Ruinfall(10.45f)], [], from, to, 10f, 11.5f, 0.25f, snapshotCushionSec: 0.2f));
        Assert.True(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in Domain, [Ruinfall(10.65f)], [], from, to, 10f, 11.5f, 0.25f, snapshotCushionSec: 0.2f));
    }

    [Fact]
    public void OnlySlidingThroughTheSnapshotWindowCanBePushedIntoAHole()
    {
        var arena = ArenaBounds.CreateComposite(
            ArenaBounds.CreateCircle(Vector2.Zero, 20f),
            [ArenaBounds.CreateCircle(new Vector2(0f, 10f), 1f)]);
        var domain = WalkableDomain.FromArena(arena);
        var kb = KnockbackPreImage.CreateDirectional(Vector2.UnitY, 10f, 10.3f).ToHazardPrimitive(in arena);
        // 滑行本身不碰洞。两个端点都能安全落地，快照提前约 0.15 秒时起飞则会掉进洞里。
        var from = new Vector2(-4f, 0f);
        var to = new Vector2(4f, 0f);
        Assert.True(kb.SignedDistanceAt(from, kb.StartSec) > 0.25f);
        Assert.True(kb.SignedDistanceAt(to, kb.StartSec) > 0.25f);
        Assert.False(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in domain, [kb], [], from, to, 10f, 11.5f, 0.25f, snapshotCushionSec: 0.3f));
        Assert.True(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in domain, [kb], [], from, to, 10f, 11.5f, 0.25f, snapshotCushionSec: 0.3f, isBlink: true));
        Assert.True(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in domain, [kb], [], from, to, 10f, 11.5f, 0.25f, snapshotCushionSec: 0f));
    }

    [Fact]
    public void OldDisplayTailAndDistantKnockbackDoNotBlockMobility()
    {
        // 击退的 EndSec 含显示余量，已结算和远期预告均不应当作地火持续挡路。
        Assert.True(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in Domain, [Ruinfall(9.9f), Ruinfall(10.2f) with { DangerWeight = 0f }], [Ruinfall(18f)],
            new(105f, 89f), new(105f, 97f), 10f, 20f, 0.25f, snapshotCushionSec: 0.1f));
    }

    [Fact]
    public void UnopposedReturnAndEscapeFromUnsafeLaunchRemainAvailable()
    {
        Assert.True(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in Domain, [], [], new(105f, 89f), new(105f, 97f), 10f, 11.5f, 0.25f));
        Assert.True(WorldHintsAndEdgeLogSystem.IsSegmentSafeForTeleport(
            in Domain, [Ruinfall(10.9f)], [], new(105f, 97f), new(105f, 89f),
            10f, 11.5f, 0.25f, allowStrictSurvivalProgress: true));
    }
}
