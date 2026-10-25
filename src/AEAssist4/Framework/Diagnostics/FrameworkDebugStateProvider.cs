using System.Text.Json.Nodes;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;

namespace AEAssist4.Framework.Diagnostics;

// 框架自身的那一段投影：回答"现在跑的到底是哪一份构建、日志在哪、级别是什么、调试接口自己开着没有"。
//
// **这是本目录唯一一个具体 section**，也是"新增 section 去 Modules 实现"那条约定的唯一例外：
// 这几个事实的真相来源全在 Core 自己身上（`App.Initialize` 收到的目录、Core 程序集、`CoreLogger`、
// `DebugRpcState`），放进任何一个业务模块都会让那个模块反向依赖框架的引导状态。
//
// 为什么值得单独占一段：`Output/Debug/` 与 `Output/Release/` 各有一份 `Log/`，目录名本身分不出
// "用户手上这份包是哪一个"，而"把日志发我看看"整条流程都建立在这个答案上。
[Service(typeof(IDebugStateProvider))]
internal sealed class FrameworkDebugStateProvider(DebugRpcState state) : IDebugStateProvider
{
    private const string RuntimeSection = "runtime";

    // 版本从程序集读，**不写字面量**：写死的数字会在下一次发版之后安静地变成假话。
    // 它只到 `AssemblyVersion` 这一层，Debug 包与 Release 包的差别要靠 `baseDir` 看出来。
    private static readonly string CoreVersion = typeof(App).Assembly.GetName().Version?.ToString() ?? "unknown";

    public IReadOnlyList<DebugSectionInfo> Sections { get; } =
    [
        new(RuntimeSection, "Which build is running, where its log is, the current log level, and whether the debug endpoint itself is up.")
    ];

    public bool Project(string section, JsonObject target, DebugProjectionLimits limits)
    {
        if (section != RuntimeSection)
            return false;

        // 两个目录都取自 `App` 初始化时收到的那一个入参，**不在这里另拼一遍**：`Path.GetDirectoryName`
        // 之类的推导在 Loader 与模拟器下给出的不是同一个根，而"这是哪一份构建"正是靠它答的。
        target["baseDir"] = App.BaseDirectory;
        target["logDir"] = App.LogDirectory;
        target["coreVersion"] = CoreVersion;
        // 级别写成枚举名不写数字：读的人要的是"Debug 还是 Info"，而投影不跑在热路径上。
        target["logLevel"] = CoreLogger.MinimumLevel.ToString();
        // 四个值全取自服务器写的那一份 `DebugRpcState`，不在这里重读一遍配置：`Start()`/`Stop()`
        // 已经把"配置里开着"写进 `Status.Enabled`，两处各读一次迟早会有一处先变。
        target["rpc"] = new JsonObject
        {
            ["enabled"] = state.Status.Enabled,
            ["bound"] = state.Status.Bound,
            ["url"] = state.Status.Url,
            ["failureReason"] = state.Status.FailureReason
        };
        return true;
    }
}
