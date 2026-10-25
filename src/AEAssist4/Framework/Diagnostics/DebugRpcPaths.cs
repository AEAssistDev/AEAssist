using AEAssist4.Framework.Di;

namespace AEAssist4.Framework.Diagnostics;

// `IDebugRpcPaths` 的生产实现：唯一真相来源是 `App.LogDirectory`。
[Service(typeof(IDebugRpcPaths))]
internal sealed class DebugRpcPaths : IDebugRpcPaths
{
    public string LogDirectory => App.LogDirectory;
}
