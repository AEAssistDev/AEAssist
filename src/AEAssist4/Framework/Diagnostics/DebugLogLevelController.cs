using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using Dalamud.Plugin;

namespace AEAssist4.Framework.Diagnostics;

// IDebugLogLevelController 实现：把调试端点的 /loglevel 接到 CoreLogger，
// 并双向同步 Configuration.CombatRoutine.VerboseLog，确保重启后与 App.Initialize 的初始级别一致。
[Service(typeof(IDebugLogLevelController))]
public sealed class DebugLogLevelController(Configuration configuration, IDalamudPluginInterface pluginInterface) : IDebugLogLevelController
{
    // 返回的是 `LogLevel` 枚举名（`Debug` / `Info` / `Warning` / `Error`），不是 Serilog 的
    // `Information`——两端用同一套名字，读的人不必在两套词之间翻译。
    public string Current => CoreLogger.MinimumLevel.ToString();

    public string? Set(string level)
    {
        var parsed = Parse(level);
        if (parsed is null)
            return null;

        var previous = CoreLogger.MinimumLevel;
        CoreLogger.SetMinimumLevel(parsed.Value);

        // 双向：只有 Debug 算"详细日志"。这条与 CombatRoutine 那个勾选框写同一个字段，
        // 所以两边永远一致——它同时是"下次启动还生效"的唯一机制。
        configuration.CombatRoutine.VerboseLog = parsed.Value == LogLevel.Debug;
        configuration.Save(pluginInterface);

        return previous.ToString();
    }

    private static LogLevel? Parse(string level) => level.Trim().ToLowerInvariant() switch
    {
        "debug" => LogLevel.Debug,
        // 两个名字都收：`Info` 是本仓的枚举名，`Information` 是 Serilog 的名字，而人两种都会敲。
        "info" or "information" => LogLevel.Info,
        "warning" or "warn" => LogLevel.Warning,
        "error" => LogLevel.Error,
        _ => null
    };
}
