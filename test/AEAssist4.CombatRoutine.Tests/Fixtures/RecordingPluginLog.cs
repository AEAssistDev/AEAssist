using System.Collections.Concurrent;
using Dalamud.Plugin.Services;

namespace AEAssist4.CombatRoutine.Tests;

// `IPluginLog` 的录制器（S16）：把每个级别方法收到的消息收进队列，供断言日志原文。
//
// 两处调用点各自持有一份副本（`ProductionAcceptanceTests` 与 `RotationUiTests`），差别只有
// "记不记级别"与"级别名单里有没有 `Information`"。合并之后**级别名单取并集**——`CoreLogger.Info`
// 走的是 `IPluginLog.Information`（`CoreLogger.cs:124`），名单里漏掉一个级别，那条日志就会静默不进录制器，
// 而断言落空看起来像"功能没打日志"。**新增级别时记得同步这里。**
//
// `CoreLogger` 的 Dalamud 双写目标是**进程级静态字段**，装上之后别的测试类打进来的行也会落在这里，
// 所以断言只认本条消息独有的字面量。
internal sealed class RecordingPluginLog
{
    private static readonly string[] Levels =
        ["Warning", "Error", "Information", "Info", "Debug", "Verbose", "Fatal"];

    private readonly ConcurrentQueue<(string Level, string Message)> _lines = new();

    public RecordingPluginLog() => Log = DispatchProxyStub.Create<IPluginLog>((method, args) =>
    {
        if (args is { Length: >= 1 } && args[0] is string message && Levels.Contains(method.Name))
            _lines.Enqueue((method.Name, message));
        return DispatchProxyStub.Default(method.ReturnType);
    });

    public IPluginLog Log { get; }

    // 全部消息（不分级别）。`ProductionAcceptanceTests` 用它按内容找行。
    public string[] Messages => _lines.Select(line => line.Message).ToArray();

    // 只看 Error 级、且消息里含这段独有字面量的行。
    public string[] ErrorsMatching(string text) => Matching("Error", text);

    // 同上，Info 级。
    public string[] InfosMatching(string text) => Matching("Information", text);

    private string[] Matching(string level, string text) => _lines
        .Where(line => line.Level == level && line.Message.Contains(text, StringComparison.Ordinal))
        .Select(line => line.Message)
        .ToArray();
}
