using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>读取 P2 标签 JSONL 的全部行（含括号判定为 BracketDisagree 的行），供诊断统计用；训练路径仍用 <see cref="Policy.LearnedPolicyLabelReader"/>。</summary>
public static class P2DiagLabelReader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>读取文件中的全部标签行；文件不存在抛 <see cref="FileNotFoundException"/>。</summary>
    public static IReadOnlyList<LearnedLabelRow> ReadAll(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!File.Exists(path))
            throw new FileNotFoundException("label dataset not found", path);
        var rows = new List<LearnedLabelRow>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            rows.Add(JsonSerializer.Deserialize<LearnedLabelRow>(line, Options)
                     ?? throw new InvalidDataException($"empty label row in {path}"));
        }

        return rows;
    }
}
