using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>验证脱战动作开关、脱战准备与首发攻击的提交边界。</summary>
public sealed partial class PictomancerCombatRunTests
{
    [Fact]
    public void DoesNotActOutOfCombatWhenTheHostSwitchIsOff()
    {
        // 默认「脱战动作」关闭：选中敌对目标后不出手，等倒计时或真正进战。
        var attempts = Run(100, enemyCount: 1, duration: 10_000, startsOutOfCombat: true);
        Assert.Empty(attempts);
    }

    [Fact]
    public void PaintsAllThreeCanvasesOutOfCombatWhenTheHostSwitchIsOn()
    {
        var attempts = Run(100, enemyCount: 0, duration: 10_000, startsOutOfCombat: true,
            allowOutOfCombatActions: true);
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
    public void SelectedEnemyNotInCombatDoesNotStartTheRotationOnItsOwn()
    {
        var attempts = Run(100, enemyCount: 1, duration: 18_000, startsOutOfCombat: true);
        Assert.DoesNotContain(attempts, x => x.TargetObjectId == Dummy);
    }

    [Fact]
    public void PullsTheSelectedEnemyWhenTheHostSwitchIsOn()
    {
        var attempts = Run(100, enemyCount: 1, duration: 18_000, startsOutOfCombat: true,
            allowOutOfCombatActions: true);

        var firstAttack = attempts.First(x => x.TargetObjectId == Dummy);
        Assert.Equal(34650u, firstAttack.ActualId);
        Assert.InRange(firstAttack.SubmittedAtMs, 0, 5_000);
    }

    [Fact]
    public void ContinuesPaintingButDoesNotPullATargetOutOfRange()
    {
        // 出射程仍只补画布：脱战预铺需要显式打开宿主开关。
        var attempts = Run(100, enemyCount: 1, duration: 10_000, startsOutOfCombat: true,
            allowOutOfCombatActions: true, prepare: world =>
            {
                var entities = world.Entities.ToArray();
                entities[1] = entities[1] with { Snapshot = entities[1].Snapshot with { PositionYalms = new Vector3(40, 0, 0) } };
                world.SetEntities(entities);
            });
        Assert.Equal(new uint[] { 34664, 34668, 34669 }, attempts.Select(x => x.ActualId));
    }
}
