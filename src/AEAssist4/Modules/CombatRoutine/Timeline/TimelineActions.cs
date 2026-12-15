using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 时间轴能执行的动作，全部是纯值。动作不直接提交游戏技能——它只能拉动 ACR 声明过的把手
// （named mutation / named command / hotkey），最终提交仍走调度器。

/// <summary>时间轴动作的封闭基类。</summary>
public abstract record TimelineTriggerAction
{
    private protected TimelineTriggerAction() { }
}

/// <summary>调用命名命令的动作（支持可选预构建的常量命名参数字典）。</summary>
public sealed record NamedCommandInvocationAction(
    string Name,
    IReadOnlyDictionary<string, TimelineValue>? Arguments = null) : TimelineTriggerAction;

/// <summary>变更作者设置的动作（按 mutation 键执行对应绑定）。</summary>
public sealed record SettingMutationAction(
    string MutationKey) : TimelineTriggerAction;

/// <summary>触发已声明的 hotkey binding；派发时不检查该热键的条件与启用状态——时间轴触发视为强制执行。</summary>
public sealed record HotkeyInvocationAction(
    // 热键 key。
    string HotkeyKey) : TimelineTriggerAction;
