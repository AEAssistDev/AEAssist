using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 动作的目标兼容性门禁：三首歌是射程 0 的自身技，以自身为目标（Self），
// 只在战斗状态可用、不依赖敌对目标；三件自身增伤同样是自施。
// 宿主 `DeclaredTarget` 只认 Self 声明把目标锁给玩家——声明成 Hostile 会带敌人目标
// 过 `CheckActionRange`，游戏对射程 0 的自身技回 566（超出技能距离）。
// 不可选中窗（Boss 上天）由 `BardPlanningKernel` 的时间轴门承担，不靠目标声明。
public class BardActionTargetingTests
{
    [Theory]
    [InlineData(BardAction.WanderersMinuet, 3559u)]
    [InlineData(BardAction.MagesBallad, 114u)]
    [InlineData(BardAction.ArmysPaeon, 116u)]
    public void EverySongIsSelfCast(BardAction song, uint expectedId)
    {
        ref readonly var definition = ref BardActions.Of(song);

        Assert.Equal(ActionTargetCompatibility.Self, definition.Target);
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

    // 目录声明面与职业事实表必须对歌同口径：事实表里歌没有任何 side=target 的状态，
    // 所以内核侧 RequiresHostileTarget 为 false；catalog 侧也就不能声明 Hostile。
    // 两侧分叉正是真机整场开不出歌的根因——声明成 Hostile 会带敌人目标过射程判定，
    // 游戏对射程 0 的自身技回 566。任一改回 Hostile 这条就红。
    [Theory]
    [InlineData(BardAction.WanderersMinuet, 3559u)]
    [InlineData(BardAction.MagesBallad, 114u)]
    [InlineData(BardAction.ArmysPaeon, 116u)]
    public void SongTargetDeclarationAgreesWithFactsTable(BardAction song, uint canonicalId)
    {
        ref readonly var definition = ref BardActions.Of(song);
        Assert.Equal(canonicalId, definition.CanonicalId);

        var spec = BardActionTable.Find((int)canonicalId);
        Assert.NotNull(spec);

        var factsNeedHostile = BardActionTable.RequiresHostileTarget(spec!);
        var catalogDeclaresHostile = definition.Target == ActionTargetCompatibility.Hostile;

        Assert.False(factsNeedHostile);
        Assert.Equal(factsNeedHostile, catalogDeclaresHostile);
    }
}
