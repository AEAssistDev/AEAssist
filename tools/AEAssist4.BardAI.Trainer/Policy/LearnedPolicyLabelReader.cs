using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.BardAI.Trainer.Learned;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>读取 P2-b 标签 JSONL，只保留括号判定为 Kept 的行（BracketDisagree 不入训练集）。</summary>
public static class LearnedPolicyLabelReader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>读取文件中括号判定为 Kept 的标签行。文件不存在抛 <see cref="FileNotFoundException"/>。</summary>
    public static IReadOnlyList<LearnedLabelRow> ReadKept(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!File.Exists(path))
            throw new FileNotFoundException("label dataset not found", path);
        var rows = new List<LearnedLabelRow>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            var row = JsonSerializer.Deserialize<LearnedLabelRow>(line, Options)
                      ?? throw new InvalidDataException($"empty label row in {path}");
            if (row.Bracket == LearnedLabelBracketStatus.Kept)
                rows.Add(row);
        }

        return rows;
    }
}
