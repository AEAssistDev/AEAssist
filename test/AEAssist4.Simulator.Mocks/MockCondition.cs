using AEAssist4.Simulation;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace AEAssist4.Simulator.DalamudMock;

// `ICondition` 模拟实现：仅 `InCombat` 与 `BetweenAreas` 由模拟战斗世界供电，使帧外门控（`MemApiAura.IsInCombat` / `CombatRoutineService`）与帧内状态同源；其余未模拟 flag 恒返回 false。
public class MockCondition(SimulatedCombatWorld world) : ICondition
{
    public int MaxEntries => 0;
    public nint Address => nint.Zero;

    public bool this[int flag] => IsSet((ConditionFlag)flag);
    public bool this[ConditionFlag flag] => IsSet(flag);

    public IReadOnlySet<ConditionFlag> AsReadOnlySet()
    {
        var set = new HashSet<ConditionFlag>();
        if (world.IsInCombat) set.Add(ConditionFlag.InCombat);
        if (world.IsBetweenAreas) set.Add(ConditionFlag.BetweenAreas);
        return set;
    }

    public bool Any() => world.IsInCombat || world.IsBetweenAreas;
    public bool Any(params ConditionFlag[] flags) => flags.Any(IsSet);
    // 按真值集合语义实现：AnyExcept 含给定外真值；OnlyAny 全在给定内；EqualTo 集合相等。
    public bool AnyExcept(params ConditionFlag[] except) => AsReadOnlySet().Any(flag => !except.Contains(flag));
    public bool OnlyAny(params ConditionFlag[] other) => AsReadOnlySet().All(other.Contains);
    public bool EqualTo(params ConditionFlag[] other) => AsReadOnlySet().SetEquals(other);

    public event ICondition.ConditionChangeDelegate? ConditionChange;

    private bool IsSet(ConditionFlag flag) => flag switch
    {
        ConditionFlag.InCombat => world.IsInCombat,
        ConditionFlag.BetweenAreas => world.IsBetweenAreas,
        _ => false
    };
}
