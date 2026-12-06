using Dalamud.Plugin.Services;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using DiagDebug = System.Diagnostics.Debug;

namespace AEAssist4.Simulator.DalamudMock;

// IPluginLog 的模拟实现（Debug.WriteLine）。
public class MockPluginLog : IPluginLog
{
    private static readonly ILogger _logger = new LoggerConfiguration().CreateLogger();
    private static readonly LoggingLevelSwitch _levelSwitch = new(LogEventLevel.Debug);

    public ILogger Logger => _logger;
    public LogEventLevel MinimumLogLevel { get => _levelSwitch.MinimumLevel; set => _levelSwitch.MinimumLevel = value; }

    public void Verbose(string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[VRB] {Format(messageTemplate, values)}");

    public void Verbose(Exception? exception, string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[VRB] {Format(messageTemplate, values)} {exception}");

    public void Debug(string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[DBG] {Format(messageTemplate, values)}");

    public void Debug(Exception? exception, string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[DBG] {Format(messageTemplate, values)} {exception}");

    public void Information(string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[INF] {Format(messageTemplate, values)}");

    public void Information(Exception? exception, string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[INF] {Format(messageTemplate, values)} {exception}");

    public void Info(string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[INF] {Format(messageTemplate, values)}");

    public void Info(Exception? exception, string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[INF] {Format(messageTemplate, values)} {exception}");

    public void Warning(string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[WRN] {Format(messageTemplate, values)}");

    public void Warning(Exception? exception, string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[WRN] {Format(messageTemplate, values)} {exception}");

    public void Error(string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[ERR] {Format(messageTemplate, values)}");

    public void Error(Exception? exception, string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[ERR] {Format(messageTemplate, values)} {exception}");

    public void Fatal(string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[FTL] {Format(messageTemplate, values)}");

    public void Fatal(Exception? exception, string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[FTL] {Format(messageTemplate, values)} {exception}");

    public void Write(LogEventLevel level, Exception? exception, string messageTemplate, params object[] values)
        => DiagDebug.WriteLine($"[{level.ToString().Substring(0, 3).ToUpper()}] {Format(messageTemplate, values)} {exception}");

    private static string Format(string template, object[] values)
        => values.Length == 0 ? template : string.Format(template, values);
}
