using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 标签数据集的 JSONL 写出：一行一个 <see cref="LearnedLabelRow"/>，UTF-8 无 BOM，换行符 \n。
/// 同一输入逐字节相同（属性顺序固定，数值用 System.Text.Json 的往返格式）。
/// 文件名 <c>&lt;set&gt;-&lt;seed&gt;.jsonl</c>，seed 为基础种子的十六进制。
/// </summary>
public static class LearnedLabelDataset
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>集名 + 种子得到的文件名。</summary>
    public static string FileName(string setName, ulong seed) => $"{setName}-{seed:X16}.jsonl";

    /// <summary>把行逐行写入 <paramref name="path"/>（覆盖已有文件）。</summary>
    public static void Write(string path, IEnumerable<LearnedLabelRow> rows)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(rows);
        var builder = new StringBuilder();
        foreach (var row in rows)
            builder.Append(JsonSerializer.Serialize(row, JsonOptions)).Append('\n');
        File.WriteAllText(path, builder.ToString(), new UTF8Encoding(false));
    }
}
