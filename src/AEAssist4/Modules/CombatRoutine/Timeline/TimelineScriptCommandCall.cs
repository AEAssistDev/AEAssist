using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>受控时间轴脚本缓冲的单次命名命令调用（含可选命名参数字典）。</summary>
public readonly record struct TimelineScriptCommandCall(
    // 命令名。
    string CommandName,
    // 可选命名参数字典；无参数调用时为 null。
    IReadOnlyDictionary<string, TimelineValue>? Arguments = null);
