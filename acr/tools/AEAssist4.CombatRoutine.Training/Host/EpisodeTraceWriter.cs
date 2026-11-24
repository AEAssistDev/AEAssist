using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// JSONL 轨迹写入器：一行一条记录、覆盖写——一个文件恰好一场 episode（`start` 是第一行、`end` 是最后一行），
/// 要保留多场就一场一个路径。属性名 camelCase，读不到的事实写 <c>null</c> 而不省略字段，所以每行的键集固定。
/// </summary>
public sealed class EpisodeTraceWriter : IDisposable
{
    // 不加 `WriteIndented`：缩进会把一条记录拆成多行，按行读的下游（File.ReadLines / jq -c）会把每行当成坏 JSON。
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly StreamWriter _writer;

    /// <summary>打开（或覆盖）一个轨迹文件；目录不存在就建。</summary>
    public EpisodeTraceWriter(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        _writer = new StreamWriter(fullPath, append: false);
    }

    public void Write(EpisodeTraceRecord record) =>
        _writer.WriteLine(JsonSerializer.Serialize(record, SerializerOptions));

    public void Dispose() => _writer.Dispose();
}
