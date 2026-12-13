using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>验证脱战准备与首发攻击的提交边界。</summary>
public sealed partial class PictomancerCombatRunTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void OnlyPaintsAllThreeCanvasesOutOfCombatByDefault(int enemyCount)
    {
        var attempts = Run(100, enemyCount, duration: 10_000, startsOutOfCombat: true);
        Assert.Equal(new uint[] { 34664, 34668, 34669 }, attempts.Select(x => x.ActualId));
        Assert.All(attempts, x => Assert.Equal(1ul, x.TargetObjectId));
    }

    [Fact]
    public void SelectedEnemyAlreadyInCombatStartsTheRotationWithoutAManualAttack()
    {
        var attempts = Run(100, enemyCount: 1, duration: 18_000, startsOutOfCombat: true, prepare: world =>
        {
            var entities = world.Entities.ToArray();
            entities[1] = entities[1] with { Snapshot = entities[1].Snapshot with { InCombat = true } };
            world.SetEntities(entities);
        });

        var firstAttack = attempts.First(x => x.TargetObjectId == Dummy);
        Assert.Equal(34650u, firstAttack.ActualId);
        Assert.Equal(Dummy, firstAttack.TargetObjectId);
        Assert.InRange(firstAttack.SubmittedAtMs, 0, 600);
        Assert.Contains(attempts, x => x.ActionKind == ActionKind.Gcd && x.TargetObjectId == Dummy
            && x.SubmittedAtMs > firstAttack.SubmittedAtMs);
    }

    [Fact]
    public void ProactiveAttackPullsTheSelectedEnemyAfterPaintingAllThreeCanvases()
    {
        var attempts = Run(100, enemyCount: 1, duration: 18_000, startsOutOfCombat: true,
            enableProactiveAttack: true);

        Assert.Equal(new uint[] { 34664, 34668, 34669, 34650 }, attempts.Take(4).Select(x => x.ActualId));
        Assert.All(attempts.Take(3), x => Assert.Equal(1ul, x.TargetObjectId));
        Assert.Equal(Dummy, attempts[3].TargetObjectId);
        Assert.InRange(attempts[3].SubmittedAtMs, 0, 5_000);
    }

    [Fact]
    public void ContinuesPaintingButDoesNotPullATargetOutOfRange()
    {
        var attempts = Run(100, enemyCount: 1, duration: 10_000, startsOutOfCombat: true,
            enableProactiveAttack: true, prepare: world =>
            {
                var entities = world.Entities.ToArray();
                entities[1] = entities[1] with { Snapshot = entities[1].Snapshot with { PositionYalms = new Vector3(40, 0, 0) } };
                world.SetEntities(entities);
            });
        Assert.Equal(new uint[] { 34664, 34668, 34669 }, attempts.Select(x => x.ActualId));
    }
}
