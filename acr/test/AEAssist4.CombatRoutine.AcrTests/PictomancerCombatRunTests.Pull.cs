using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>验证脱战准备和首发攻击均能经宿主队列提交。</summary>
public sealed partial class PictomancerCombatRunTests
{
    [Fact]
    public void PaintsAllThreeCanvasesOutOfCombatWithoutATarget()
    {
        var attempts = Run(100, enemyCount: 0, duration: 10_000, startsOutOfCombat: true);
        Assert.Equal(new uint[] { 34664, 34668, 34669 }, attempts.Select(x => x.ActualId));
        Assert.All(attempts, x => Assert.Equal(1ul, x.TargetObjectId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectedEnemyStartsTheRotationWithoutAManualAttack(bool enemyInCombat)
    {
        var attempts = Run(100, enemyCount: 1, duration: 18_000, startsOutOfCombat: true, prepare: world =>
        {
            if (enemyInCombat)
            {
                var entities = world.Entities.ToArray();
                entities[1] = entities[1] with { Snapshot = entities[1].Snapshot with { InCombat = true } };
                world.SetEntities(entities);
            }
        });

        var firstAttack = attempts.First(x => x.TargetObjectId == Dummy);
        Assert.Equal(34650u, firstAttack.ActualId);
        Assert.Equal(Dummy, firstAttack.TargetObjectId);
        Assert.InRange(firstAttack.SubmittedAtMs, 0, enemyInCombat ? 600 : 5_000);
        Assert.Contains(attempts, x => x.ActionKind == ActionKind.Gcd && x.TargetObjectId == Dummy
            && x.SubmittedAtMs > firstAttack.SubmittedAtMs);
    }

    [Fact]
    public void ContinuesPaintingButDoesNotPullATargetOutOfRange()
    {
        var attempts = Run(100, enemyCount: 1, duration: 10_000, startsOutOfCombat: true, prepare: world =>
        {
            var entities = world.Entities.ToArray();
            entities[1] = entities[1] with { Snapshot = entities[1].Snapshot with { PositionYalms = new Vector3(40, 0, 0) } };
            world.SetEntities(entities);
        });
        Assert.Equal(new uint[] { 34664, 34668, 34669 }, attempts.Select(x => x.ActualId));
    }
}
