using AEAssist4.CombatRoutine.Contracts;
using ContractExecutionResult = AEAssist4.CombatRoutine.Contracts.ActionExecutionResult;

namespace AEAssist4.CombatRoutine;

// CombatRoutine 调度服务的公开 API（宿主侧）。
public interface ICombatRoutineService
{
    bool IsEnabled { get; set; }
    bool IsPaused { get; set; }
    bool IsStopped { get; set; }
    bool IsAutoMitigationEnabled { get; set; }
    bool IsBurstEnabled { get; set; }
    bool IsAoeEnabled { get; set; }
    /// <summary>脱战动作开关：默认关闭；开启后 ACR 才在脱战且无倒计时时执行预铺/开怪（Pull 队列）。</summary>
    bool IsOutOfCombatActionsEnabled { get; set; }
    /// <summary>当前生效的禁咏唱/临时停手状态 id；无停手状态时为 null（供用户面轻量查询，避免构造全量 Snapshot）。</summary>
    uint? NoCastingStatusId => null;
    CombatRoutineSnapshot Snapshot { get; }
    ContractExecutionResult RequestSprint(string source = "ui-sprint");
    /// <summary>调用命名命令。<paramref name="invokerKey"/> 是触发它的把手名（热键 key 等），只用于诊断来源。</summary>
    bool InvokeNamedCommand(string name, string? invokerKey = null);
    /// <summary>调用命名命令并传入可选时间轴参数。</summary>
    bool InvokeNamedCommand(string name, string? invokerKey, IReadOnlyDictionary<string, TimelineValue>? arguments)
        => InvokeNamedCommand(name, invokerKey);
    PriorityRequestResult SubmitPriorityRequest(PriorityRequestTemplate template, InvocationKind sourceKind, string sourceKey) => new(PriorityRequestSubmitOutcome.Unavailable, null, PriorityRequestReason.Closing);
    /// <summary>当前场景下属于当前 ACR 的候选时间轴显示名（按名排序）。UI 用它渲染下拉；空表示这个场景没有可用时间轴。</summary>
    IReadOnlyList<string> TimelineCandidates => [];
    /// <summary>当前生效的时间轴显示名；null 表示这个场景没有可用时间轴。</summary>
    string? ActiveTimelineName => null;
    /// <summary>临时指定本会话使用哪一份候选（null 或空串 = 回到自动挑第一份）。不落盘，换 rotation 或重载即失效。</summary>
    void SelectTimeline(string? candidateName) { }
    /// <summary>请求下一帧强制从磁盘重新加载当前场景时间轴。</summary>
    void ReloadTimeline() { }
    /// <summary>当前时间轴运行时状态快照（含加载结果、阶段、脚本状态与复盘事件数）。</summary>
    TimelineRuntimeStatus TimelineStatus => new(null, null, EncounterTimelineLoadOutcome.None, null, null, 0, TimelineScriptRuntimeState.None, null, string.Empty, 0);
    /// <summary>构建当前场次时间轴执行复盘的 Markdown 摘要（供复制到 AI 迭代）。</summary>
    string BuildTimelineRecapMarkdown() => string.Empty;
}

// 调度服务反向调用的宿主接口（设置当前 rotation）。
public interface ICombatRoutineHost
{
    /// <summary>设置当前生效的 rotation（可为 null 表示清空）。</summary>
    void SetCurrentRotation(LoadedRotation? rotation);
}
