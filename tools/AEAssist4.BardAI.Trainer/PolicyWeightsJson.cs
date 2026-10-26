using System.Text;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 训练器落盘基因组用的 JSON 写法（`version` / `metadata` / `w`）。只把输出改成**缩进两格**，
/// 让权重文件能直接 review/diff，而不是折成一行；`GenomeLoader.LoadWeights` 读回来仍是同一份基因组。
/// <para>
/// 形状沿用旧权重文件：`w` 现在是 10 维 `BardTuning.ToWeights()`；旧 388 维文件的解码已随 X1 删除。
/// </para>
/// </summary>
public static class PolicyWeightsJson
{
    /// <summary>把基因组写成多行缩进 JSON（`version`、`metadata`、`w`）。</summary>
    public static string ToJson(float[] weights, string metadata)
    {
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentNullException.ThrowIfNull(metadata);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteString("metadata", metadata);
            writer.WriteStartArray("w");
            foreach (var weight in weights)
                writer.WriteNumberValue(weight);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
