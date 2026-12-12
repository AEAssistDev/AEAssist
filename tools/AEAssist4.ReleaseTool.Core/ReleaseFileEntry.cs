namespace AEAssist4.ReleaseTool.Core;

// 发布清单中的单个文件：路径相对发布包根，module 决定客户端落点。
public sealed class ReleaseFileEntry
{
    public string Path { get; init; } = string.Empty;

    public string Module { get; init; } = string.Empty;

    public long Size { get; init; }

    public string Sha256 { get; init; } = string.Empty;
}
