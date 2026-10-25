using AEAssist4.Framework.MemApi;
using Dalamud.Game.ClientState.Conditions;
using DalumdCondition = Dalamud.Plugin.Services.ICondition;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// "玩家被占用"这道闸门的判据表。
//
// 它的出发点是一次缺口：执行门以前只看"死了没有 / 在不在读图"（`CombatRoutineService.RunFrame`），
// 于是骑乘、飞行、过场、任务事件、镶嵌这些东西里照样每帧提交动作。旧框架的
// `SpellHelper.IsPlayerOccupied` 管着 14 项，这里是它的新址；`IsTargetable` 不在这张表里——
// 它不是 condition flag，而且 `MemApiCombat.IsTargetable` 已经单独回答。
public sealed class PlayerOccupancyGateTests
{
    [Theory]
    [InlineData(ConditionFlag.OccupiedInQuestEvent)]
    [InlineData(ConditionFlag.OccupiedInCutSceneEvent)]
    [InlineData(ConditionFlag.Occupied33)]
    [InlineData(ConditionFlag.Occupied38)]
    [InlineData(ConditionFlag.Mounted)]
    [InlineData(ConditionFlag.RolePlaying)]
    [InlineData(ConditionFlag.InFlight)]
    [InlineData(ConditionFlag.Diving)]
    [InlineData(ConditionFlag.Swimming)]
    [InlineData(ConditionFlag.Unconscious)]
    [InlineData(ConditionFlag.InThisState89)]
    [InlineData(ConditionFlag.MeldingMateria)]
    [InlineData(ConditionFlag.BetweenAreas51)]
    public void EachOccupiedConditionBlocksTheGate(ConditionFlag flag)
        => Assert.True(new MemApiAura(new FakeCondition(flag)).IsPlayerOccupied());

    // 反方向：一个只是站着（或者只是在战斗里）的玩家不算被占住。
    // 没有这一条，`IsPlayerOccupied` 恒真的实现也能让上面那组全绿。
    [Fact]
    public void AnIdlePlayerIsNotOccupied()
    {
        Assert.False(new MemApiAura(new FakeCondition()).IsPlayerOccupied());
        Assert.False(new MemApiAura(new FakeCondition(ConditionFlag.InCombat)).IsPlayerOccupied());
    }

    // 读图不在这个方法的范围内：`RunFrame` 把 `IsBetweenAreas` 单独当一位事实报进 `ACR state:`，
    // 两者混起来会让那行日志再也分不出"在读图"和"被占住"。
    [Fact]
    public void BetweenAreasIsReportedSeparatelyInsteadOfThroughOccupancy()
        => Assert.False(new MemApiAura(new FakeCondition(ConditionFlag.BetweenAreas)).IsPlayerOccupied());

    // `ICondition` 的测试替身：只回答"这个字符串集合里有没有那个 flag"，
    // 其余成员按值类型默认值——不列出就是这条用例不需要它，不是它等于默认值。
    private sealed class FakeCondition(params ConditionFlag[] flags) : DalumdCondition
    {
        private readonly HashSet<ConditionFlag> _flags = [.. flags];

        public int MaxEntries => 0;
        public nint Address => nint.Zero;
        public bool this[int flag] => _flags.Contains((ConditionFlag)flag);
        public bool this[ConditionFlag flag] => _flags.Contains(flag);
        public IReadOnlySet<ConditionFlag> AsReadOnlySet() => _flags;
        public bool Any() => _flags.Count > 0;
        public bool Any(params ConditionFlag[] others) => others.Any(_flags.Contains);
        public bool AnyExcept(params ConditionFlag[] except) => _flags.Any(flag => !except.Contains(flag));
        public bool OnlyAny(params ConditionFlag[] other) => _flags.All(other.Contains);
        public bool EqualTo(params ConditionFlag[] other) => _flags.SetEquals(other);
        public event DalumdCondition.ConditionChangeDelegate? ConditionChange
        {
            add { }
            remove { }
        }
    }
}
