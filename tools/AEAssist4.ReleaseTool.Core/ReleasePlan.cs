namespace AEAssist4.ReleaseTool.Core;

// 发布计划：上传/删除/未变三组文件与字节数。
public sealed class ReleasePlan
{
    public List<ReleaseFileEntry> Upload { get; } = [];

    public List<ReleaseFileEntry> Delete { get; } = [];

    public List<ReleaseFileEntry> Unchanged { get; } = [];

    public long UploadBytes { get; private set; }

    public long DeleteBytes { get; private set; }

    public bool FirstPublish { get; init; }

    internal void AddUpload(ReleaseFileEntry entry)
    {
        Upload.Add(entry);
        UploadBytes += entry.Size;
    }

    internal void AddDelete(ReleaseFileEntry entry)
    {
        Delete.Add(entry);
        DeleteBytes += entry.Size;
    }
}
