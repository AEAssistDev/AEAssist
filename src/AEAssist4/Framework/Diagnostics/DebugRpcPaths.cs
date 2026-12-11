using AEAssist4.Framework.Di;

namespace AEAssist4.Framework.Diagnostics;

// `IDebugRpcPaths` 的生产实现：优先取已初始化布局（App / DI 注入的 RuntimePathLayout）。
[Service(typeof(IDebugRpcPaths))]
public sealed class DebugRpcPaths(RuntimePathLayout? pathLayout = null) : IDebugRpcPaths
{
    public string LogDirectory => !string.IsNullOrEmpty(App.LogDirectory)
        ? App.LogDirectory
        : pathLayout?.LogDirectory ?? string.Empty;
}
