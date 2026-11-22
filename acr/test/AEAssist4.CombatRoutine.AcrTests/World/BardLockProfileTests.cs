using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 动画锁档位表：默认档必须与动作表逐位一致，压力档必须真的按动作族给出 500/600/700。
// 一档一测，数值来自 `BardLockProfile` 的常量而不是抄一遍字面量，换档位时两边一起动。
public class BardLockProfileTests
{
    [Fact]
    public void DefaultProfileIsTheActionTableUnchanged()
    {
        var applied = BardLockProfile.Apply(BardActionTable.BardDefaults, BardLockProfileKind.Default);

        Assert.Same(BardActionTable.BardDefaults, applied);
        Assert.All(BardActionTable.BardDefaults, spec =>
            Assert.Equal(SimulatedActionTiming.DefaultAnimationLockMs, spec.AnimationLockMs));
    }

    [Fact]
    public void DefaultProfileKeepsThePotionLock()
    {
        var potion = Assert.IsType<SimulatedActionSpec>(BardActionTable.BardPotion);

        Assert.Equal(BardActionTable.BardPotionAnimationLockMs, potion.AnimationLockMs);
        Assert.Equal(BardActionTable.BardPotionAnimationLockMs,
            BardLockProfile.LockMsFor(potion, BardLockProfileKind.Default));
    }

    [Theory]
    [InlineData(16495u, 600f)]  // 爆发射击：武器技能 GCD
    [InlineData(7409u, 600f)]   // 辉煌箭：武器技能 GCD
    [InlineData(114u, 700f)]    // 贤者之歌
    [InlineData(3559u, 700f)]   // 放浪神之歌
    [InlineData(7404u, 500f)]   // 绝峰箭：1 秒复唱的短 oGCD
    [InlineData(3558u, 500f)]   // 九天连箭：15 秒复唱的短 oGCD
    [InlineData(101u, 600f)]    // 猛者：120 秒 oGCD，留在 600 档
    public void StressProfileAssignsLocksByActionFamily(uint actionId, float expectedLockMs)
    {
        var spec = BardActionTable.BardDefaults.Single(candidate => candidate.ActionId == actionId);

        Assert.Equal(expectedLockMs, BardLockProfile.LockMsFor(spec, BardLockProfileKind.Stress));
    }

    [Fact]
    public void StressProfileCoversThreeDistinctLockValues()
    {
        var applied = BardLockProfile.Apply(BardActionTable.BardDefaults, BardLockProfileKind.Stress);

        var values = applied.Select(spec => spec.AnimationLockMs).Distinct().Order().ToArray();
        Assert.Contains(BardLockProfile.StressShortOgcdLockMs, values);
        Assert.Contains(BardLockProfile.StressWeaponSkillLockMs, values);
        Assert.Contains(BardLockProfile.StressSongOrCastLockMs, values);
    }

    [Fact]
    public void StressProfileDoesNotMutateTheSourceTable()
    {
        _ = BardLockProfile.Apply(BardActionTable.BardDefaults, BardLockProfileKind.Stress);

        Assert.All(BardActionTable.BardDefaults, spec =>
            Assert.Equal(SimulatedActionTiming.DefaultAnimationLockMs, spec.AnimationLockMs));
    }

    [Fact]
    public void StressProfileKeepsThePotionLock()
    {
        var potion = Assert.IsType<SimulatedActionSpec>(BardActionTable.BardPotion);

        Assert.Equal(BardActionTable.BardPotionAnimationLockMs,
            BardLockProfile.LockMsFor(potion, BardLockProfileKind.Stress));
    }
}
