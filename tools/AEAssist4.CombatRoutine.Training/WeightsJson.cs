using System.Text;
using System.Text.Json;

namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 训练器落盘基因组用的 JSON 写法（`version` / `metadata` / `w`），缩进两格以便 review/diff；
/// `GenomeLoader.LoadWeights` 读回来是同一份基因组。
/// </summary>
public static class WeightsJson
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
