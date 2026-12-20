namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 宿主提供给受控职业时间轴脚本回调的运行时上下文：
/// 读面仅暴露阶段快照、不可变副本轴、声明标志/整数、ACR 命名事实与战斗耗时；
/// 写面全部在宿主侧缓冲，并按白名单与声明表校验后在安全时机生效。
/// </summary>
public interface ITimelineJobContext
{
    /// <summary>当前阶段状态机快照。</summary>
    TimelinePhaseState PhaseState { get; }

    /// <summary>当前生效的副本时间轴快照；未绑定副本轴时为 null。</summary>
    TimelineSchedule? Schedule { get; }

    /// <summary>当前战斗已流逝毫秒数（不可用时为 0）。</summary>
    long CombatElapsedMs { get; }

    /// <summary>宿主提供的当前队伍位置标记（MT/ST/H1/H2/D1-D4）；未设置时为 <see cref="PartyPosition.None"/>。</summary>
    PartyPosition PartyPosition => AEAssist4.CombatRoutine.Contracts.PartyPosition.None;

    /// <summary>读取当前 run 中通过 <c>DeclareFlag</c> 声明的布尔标志值。</summary>
    bool GetFlag(string name);

    /// <summary>读取当前 run 中通过 <c>DeclareInt</c> 声明的整数状态值。</summary>
    long GetInt(string name);

    /// <summary>读取当前 Rotation 写入的命名事实。</summary>
    bool TryGetFact(string name, out TimelineValue value);

    /// <summary>写入当前 run 中已声明的布尔标志值。</summary>
    void SetFlag(string name, bool value);

    /// <summary>写入当前 run 中已声明的整数状态值。</summary>
    void SetInt(string name, long value);

    /// <summary>缓冲调用当前 Rotation 声明的命名命令（<c>commandName</c>）。</summary>
    void InvokeCommand(string commandName);

    /// <summary>缓冲调用当前 Rotation 声明的命名命令并传入单个参数。</summary>
    void InvokeCommand(string commandName, string argName, TimelineValue argValue)
        => InvokeCommand(commandName, (argName, argValue));

    /// <summary>缓冲调用当前 Rotation 声明的命名命令并传入多个命名参数。</summary>
    void InvokeCommand(string commandName, params (string Name, TimelineValue Value)[] args)
        => InvokeCommand(commandName);

    /// <summary>缓冲触发当前 Rotation 声明的设置变更（<c>mutationKey</c>）。</summary>
    void ApplyMutation(string mutationKey);

    /// <summary>缓冲触发当前 Rotation 声明的热键（<c>hotkeyKey</c>）。</summary>
    void InvokeHotkey(string hotkeyKey);

    /// <summary>缓冲暂缓自动爆发，可选设置最大持续毫秒数及是否绑定当前阶段边界。</summary>
    void HoldBurst(long maxDurationMs = 60_000, bool phaseBound = false);

    /// <summary>缓冲释放由脚本或时间轴持有的爆发暂缓。</summary>
    void ReleaseBurst();

    /// <summary>记录限流的信息日志。</summary>
    void LogInfo(string message);

    /// <summary>记录限流的告警日志。</summary>
    void LogWarning(string message);
}
