namespace AEAssist4.TrustStudio;

/// <summary>
/// Trust Studio 嵌入式回环 HTTP 服务运行配置。
/// </summary>
public sealed class TrustStudioOptions
{
    /// <summary>默认 CLI 监听端口（设为 0 时自动分配临时回环端口，供测试隔离使用）。</summary>
    public const int DefaultCliPort = 39480;

    /// <summary>监听端口（0 表示自动分配本地回环临时端口）。</summary>
    public int Port { get; init; } = DefaultCliPort;

    /// <summary>Trust 源码索引所在目录（含 <c>trust-index.json</c>；留空时自动探测 <c>TrustScripts</c> 并回退 <c>trust-packs</c>）。</summary>
    public string? ScriptsDirectory { get; init; }

    /// <summary>用户脚本覆写根目录（默认 <c>Config/Trust/Overrides</c>）。</summary>
    public string? OverridesDirectory { get; init; }

    /// <summary>Roslyn 单副本编译磁盘缓存目录（留空时自动落在临时或脚本缓存目录）。</summary>
    public string? CacheDirectory { get; init; }

    /// <summary>可选本地战斗日志允许读取目录（用于 <c>/api/parse-combat-log</c> 与 <c>/api/replay</c> 本地文件白名单校验）。</summary>
    public string? CombatLogsDirectory { get; init; }

    /// <summary>核心宿主程序集所在目录（留空时默认使用当前进程基目录）。</summary>
    public string? CoreAssemblyDirectory { get; init; }

    /// <summary>默认界面语言（<c>zh-CN</c> / <c>en</c> / <c>auto</c>）。</summary>
    public string Lang { get; init; } = "auto";

    /// <summary>CLI 启动完成后是否自动打开系统默认浏览器。</summary>
    public bool OpenBrowser { get; init; } = true;
}
