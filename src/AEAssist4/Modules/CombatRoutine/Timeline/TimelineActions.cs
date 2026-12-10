using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 时间轴能执行的动作，全部是纯值。动作不直接提交游戏技能——它只能拉动 ACR 声明过的把手
// （named mutation / named command / hotkey），最终提交仍走调度器。
// 没有"请求 plan"这一档：plan 的步骤顺序与时机是 ACR 自己的决策结果，外部数据按名字请求它
// 等于绕过 resolver 的优先级判断。外部想影响 plan 激活，只能写偏好（SettingMutationAction），
// 由 ACR 读设置后自己决定。

/// <summary>时间轴动作的封闭基类。</summary>
public abstract record TimelineTriggerAction
{
    private protected TimelineTriggerAction() { }
}

/// <summary>调用命名命令的动作。</summary>
public sealed record NamedCommandInvocationAction(
    string Name) : TimelineTriggerAction;

/// <summary>写入时间轴变量的动作。写入在下一个 Tick 生效。</summary>
public sealed record TimelineVariableMutationAction(
    // 变量名（必须在同一份发布里声明过）。
    string Name,
    // 写入的值。种类必须与声明一致。
    TimelineValue Value) : TimelineTriggerAction;

/// <summary>变更作者设置的动作（按 mutation 键执行对应绑定）。</summary>
public sealed record SettingMutationAction(
    string MutationKey) : TimelineTriggerAction;

/// <summary>触发已声明的 hotkey binding；派发时不检查该热键的条件与启用状态——时间轴触发视为强制执行。</summary>
public sealed record HotkeyInvocationAction(
    // 热键 key。
    string HotkeyKey) : TimelineTriggerAction;

/// <summary>调用受控 C# 脚本命名动作（委派给 <see cref="ITimelineScript.ExecuteAction"/>）。</summary>
public sealed record ScriptInvocationAction(
    // 脚本动作入口名（非空）。
    string Entry) : TimelineTriggerAction;
