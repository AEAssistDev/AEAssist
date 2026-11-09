using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 动作的目标兼容性门禁（用户 2026-11-09 口径）：三首歌**必须**要一个敌对目标才能用，
// 不是以自己为目标；反过来，三件自身增伤仍是自施，不该被"没有目标"挡掉。
//
// 这条读的是 `BardActions` 的静态表，所以它保护的是声明面：谁把歌改回 `Self`，
// 静默期（Boss 上天、没有别的可选中目标）就会重新出现"照唱不误"，而 KPI 抓不到。
public class BardActionTargetingTests
{
    [Theory]
    [InlineData(BardAction.WanderersMinuet, 3559u)]
    [InlineData(BardAction.MagesBallad, 114u)]
    [InlineData(BardAction.ArmysPaeon, 116u)]
    public void EverySongNeedsAHostileTarget(BardAction song, uint expectedId)
    {
        ref readonly var definition = ref BardActions.Of(song);

        Assert.Equal(ActionTargetCompatibility.Hostile, definition.Target);
        Assert.Equal(ActionKind.Ogcd, definition.Kind);
        Assert.Equal(expectedId, definition.CanonicalId);
        Assert.NotEqual(0, (int)(definition.Tags & BardActionTag.Song));
    }

    [Theory]
    [InlineData(BardAction.RagingStrikes)]
    [InlineData(BardAction.BattleVoice)]
    [InlineData(BardAction.RadiantFinale)]
    public void OwnBurstBuffsStaySelfCast(BardAction buff)
    {
        ref readonly var definition = ref BardActions.Of(buff);

        Assert.Equal(ActionTargetCompatibility.Self, definition.Target);
    }
}
