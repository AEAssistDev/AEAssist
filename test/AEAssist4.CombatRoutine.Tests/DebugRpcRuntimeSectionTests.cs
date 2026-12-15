using System.Text.Json.Nodes;
using AEAssist4.Framework.Diagnostics;
using AEAssist4.Framework.Log;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 框架自身那一段（runtime）的调试投影测试。
[Collection("CoreLogger Dalamud sink")]
public sealed class DebugRpcRuntimeSectionTests
{
    private static readonly string[] Expected = ["runtime"];

    [Fact]
    public void TheRuntimeSectionCarriesPathsVersionAndLogLevel()
    {
        var provider = new FrameworkDebugStateProvider(new DebugRpcState
        {
            Status = new DebugRpcStatus(Enabled: true, Bound: true, Url: "http://127.0.0.1:27183", FailureReason: null)
        });

        Assert.Equal(Expected, provider.Sections.Select(info => info.Name).ToArray());
        Assert.All(provider.Sections, info => Assert.False(string.IsNullOrWhiteSpace(info.Description)));

        var target = new JsonObject();

        Assert.True(provider.Project("runtime", target, DebugProjectionLimits.Default));

        // 两个目录取自 App 初始化时收到的那份，不是这里另拼一遍：`Output/Debug/` 与 `Output/Release/`
        // 各有一份 `Log/`，"现在跑的是哪一份构建"只有这两个值能答。
        Assert.Equal(App.BaseDirectory, target["baseDir"]!.GetValue<string>());
        Assert.Equal(App.LogDirectory, target["logDir"]!.GetValue<string>());

        // 版本从程序集读出来，与这份测试引用的是同一份 Core。
        Assert.Equal(typeof(App).Assembly.GetName().Version!.ToString(), target["coreVersion"]!.GetValue<string>());
        // 级别读的是 CoreLogger 的当前出口——不是编译期常量，也不是 IsDebugEnabled 那个两档布尔。
        Assert.Equal(CoreLogger.MinimumLevel.ToString(), target["logLevel"]!.GetValue<string>());

        var rpc = Assert.IsType<JsonObject>(target["rpc"]);
        Assert.True(rpc["enabled"]!.GetValue<bool>());
        Assert.True(rpc["bound"]!.GetValue<bool>());
        Assert.Equal("http://127.0.0.1:27183", rpc["url"]!.GetValue<string>());
        Assert.Null(rpc["failureReason"]);
    }

    [Fact]
    public void AFailedBindReportsTheReasonInsteadOfLookingStopped()
    {
        // 绑不上时 Status 是 Enabled=true / Bound=false / FailureReason=原因。这一段必须把三个值都如实带出来：
        // 只说"没绑上"而不说为什么，等于把人打回日志里翻——而"接口自己开着没有"正是这一段存在的理由。
        var provider = new FrameworkDebugStateProvider(new DebugRpcState
        {
            Status = new DebugRpcStatus(Enabled: true, Bound: false, Url: null, FailureReason: "address already in use")
        });

        var target = new JsonObject();

        Assert.True(provider.Project("runtime", target, DebugProjectionLimits.Default));

        var rpc = Assert.IsType<JsonObject>(target["rpc"]);
        Assert.True(rpc["enabled"]!.GetValue<bool>());
        Assert.False(rpc["bound"]!.GetValue<bool>());
        Assert.Null(rpc["url"]);
        Assert.Equal("address already in use", rpc["failureReason"]!.GetValue<string>());
    }
}
