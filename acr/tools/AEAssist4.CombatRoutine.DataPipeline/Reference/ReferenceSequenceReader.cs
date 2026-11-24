using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.CombatRoutine.DataPipeline.Reference;

/// <summary>
/// `reference-sequences.jsonl` 的整行读取器（`Cache.FflogsReferenceSequences` 只挑身份与动作键）。
/// 两份读同一文件、口径不同：轴推导只要动作键，`data reference` 要出冻结清单，必须拿到完整一行。坏行报错带路径与行号。
/// </summary>
public static class ReferenceSequenceReader
{
    /// <summary>与写入端同一口径（camelCase；`aDPS`/`rDPS` 由特性点名）。</summary>
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>读一整份 JSONL，按文件顺序返回。</summary>
    public static IReadOnlyList<ReferenceSequenceRow> Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            throw new InvalidDataException($"reference sequences not found: {path}");

        var rows = new List<ReferenceSequenceRow>();
        var index = 0;
        foreach (var line in File.ReadLines(path))
        {
            index++;
            if (string.IsNullOrWhiteSpace(line))
                continue;

            try
            {
                var row = JsonSerializer.Deserialize<ReferenceSequenceRow>(line, JsonOptions)
                    ?? throw new InvalidDataException($"{path} line {index}: row is null.");
                if (string.IsNullOrWhiteSpace(row.ReportId))
                    throw new InvalidDataException($"{path} line {index}: missing reportId.");
                if (row.FightId <= 0)
                    throw new InvalidDataException($"{path} line {index}: missing fightId.");
                if (row.BardActorId <= 0)
                    throw new InvalidDataException($"{path} line {index}: missing bardActorId.");
                rows.Add(row);
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"{path} line {index} is not valid JSON.", exception);
            }
        }

        return rows;
    }
}
