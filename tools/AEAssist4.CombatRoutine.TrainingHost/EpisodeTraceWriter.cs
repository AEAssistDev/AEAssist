using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.CombatRoutine.TrainingHost;

/// <summary>
/// JSONL 轨迹写入器：一行一条记录、覆盖写——一个文件恰好一场 episode，`start` 永远是第一行、
/// `end` 永远是最后一行。要保留多场就一场一个路径（调用方负责）。属性名统一 camelCase；
/// 读不到的事实写 `null`（不省略字段），所以每一行的键集是固定的。
/// </summary>
public sealed class EpisodeTraceWriter : IDisposable
{
    // JSONL：一行一条记录，所以这里不加 `WriteIndented`——缩进会把一条记录拆成多行，
    // 按行读的下游（`File.ReadLines` / `jq -c`）会把每一行都当成坏 JSON。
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

    /// <summary>写一行。</summary>
    public void Write(EpisodeTraceRecord record) =>
        _writer.WriteLine(JsonSerializer.Serialize(record, SerializerOptions));

    /// <inheritdoc />
    public void Dispose() => _writer.Dispose();
}
