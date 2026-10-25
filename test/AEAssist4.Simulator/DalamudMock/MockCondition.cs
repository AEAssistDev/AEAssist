using AEAssist4.Simulation;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace AEAssist4.Simulator.DalamudMock;

// ICondition 的模拟实现：只有战斗中与读图这两个 flag 有真值，它们由模拟战斗世界回答。
//
// 这两个 flag 是帧外的执行门控输入——`MemApiAura.IsInCombat()` 直接读它，而那是热键门控与执行门
// （`CombatRoutineService.cs:118`、`:149`）的输入。以前它恒 false，于是"帧里说在战斗中、帧外说不在"，
// 同一批事实两个答案。现在它读世界，帧内帧外同源。
//
// 其余 flag 模拟器不模拟（移动、施法、副本加载之类），恒 false。真值只从世界来，不在替身里另编一份。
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
    // 下面三个按"真值集合"的字面读法实现（AnyExcept = 除 given 之外还有别的为真；
    // OnlyAny = 为真的都在 given 里；EqualTo = 与 given 集合相等）。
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
