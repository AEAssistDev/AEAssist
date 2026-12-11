using System.Collections.Concurrent;
using Dalamud.Plugin.Services;

namespace AEAssist4.CombatRoutine.Tests;

// `IPluginLog` 的录制器：按日志级别收集消息文本供断言。
// `CoreLogger.Info` 走 `IPluginLog.Information`，级别名单需涵盖各常用方法以免漏录。
// `CoreLogger` 的 Dalamud 目标为进程级静态字段，断言应匹配本用例独有的消息片段。
public sealed class RecordingPluginLog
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
