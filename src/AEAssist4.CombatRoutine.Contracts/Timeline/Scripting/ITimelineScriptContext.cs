namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 宿主提供给受控 C# 时间轴脚本的运行时上下文。
/// 读面仅暴露阶段快照、不可变副本轴、时间轴变量、ACR 命名事实与战斗耗时；
/// 写面全部在宿主侧缓冲，并按当前 Rotation 声明的白名单校验后在安全时机生效。
/// </summary>
public interface ITimelineScriptContext
{
    /// <summary>当前阶段状态机快照。</summary>
    TimelinePhaseState PhaseState { get; }

    /// <summary>当前生效的副本时间轴快照；未绑定副本轴时为 null。</summary>
    TimelineSchedule? Schedule { get; }

    /// <summary>读取当前 run 中已声明的时间轴变量。</summary>
    bool TryGetVariable(string name, out TimelineValue value);

    /// <summary>读取当前 Rotation 写入的命名事实。</summary>
    bool TryGetFact(string name, out TimelineValue value);

    /// <summary>当前战斗已流逝毫秒数（不可用时为 0）。</summary>
    long CombatElapsedMs { get; }

    /// <summary>缓冲写入一个已声明的时间轴变量（下一帧生效）。</summary>
    void SetVariable(string name, TimelineValue value);

    /// <summary>缓冲触发当前 Rotation 声明的设置变更（<c>mutationKey</c>）。</summary>
    void ApplyMutation(string mutationKey);

    /// <summary>缓冲调用当前 Rotation 声明的命名命令（<c>commandName</c>）。</summary>
    void InvokeCommand(string commandName);

    /// <summary>缓冲调用当前 Rotation 声明的命名命令并传入单个参数。</summary>
    void InvokeCommand(string commandName, string argName, TimelineValue argValue)
        => InvokeCommand(commandName, (argName, argValue));

    /// <summary>缓冲调用当前 Rotation 声明的命名命令并传入多个命名参数。</summary>
    void InvokeCommand(string commandName, params (string Name, TimelineValue Value)[] args)
        => InvokeCommand(commandName);

    /// <summary>缓冲触发当前 Rotation 声明的热键（<c>hotkeyKey</c>）。</summary>
    void InvokeHotkey(string hotkeyKey);

    /// <summary>缓冲设置时间轴爆发暂缓状态。</summary>
    void SetBurstHold(bool hold);

    /// <summary>记录限流的信息日志。</summary>
    void LogInfo(string message);

    /// <summary>记录限流的告警日志。</summary>
    void LogWarning(string message);
}
