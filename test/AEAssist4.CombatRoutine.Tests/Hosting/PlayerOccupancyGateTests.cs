using AEAssist4.Framework.MemApi;
using Dalamud.Game.ClientState.Conditions;
using DalumdCondition = Dalamud.Plugin.Services.ICondition;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 玩家占用闸门判据表：覆盖与 `SpellHelper.IsPlayerOccupied` 对应的 14 项状态（不含由 `MemApiCombat.IsTargetable` 独立处理的 `IsTargetable`）。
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
