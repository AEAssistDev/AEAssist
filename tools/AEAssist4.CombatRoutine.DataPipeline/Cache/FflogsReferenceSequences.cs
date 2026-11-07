using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Cache;

/// <summary>
/// `reference-sequences.jsonl` 的读取器：每行一份 parse 的身份（rank / 玩家 / report / fight / 诗人 actor）
/// 与人类动作序列。动作空值 `patch: 0` / `aDPS: 0` 是数据源的占位，不参与身份判断。
/// 只保留身份与动作键；坏行带行号抛出，不猜字段。
/// </summary>
public static class FflogsReferenceSequences
{
    /// <summary>读一个参考集文件，按文件顺序返回。</summary>
    public static IReadOnlyList<FflogsReferenceSequence> Read(string path, string origin)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"reference sequences not found: {path}");

        var rows = new List<FflogsReferenceSequence>();
        var lines = File.ReadAllLines(path);
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line))
                continue;
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"{path} line {index + 1}: row must be an object.");

                var reportCode = FflogsCacheJson.ReadString(root, "reportId")
                    ?? throw new InvalidDataException($"{path} line {index + 1}: missing reportId.");
                var fightId = FflogsCacheJson.ReadInt(root, "fightId")
                    ?? throw new InvalidDataException($"{path} line {index + 1}: missing fightId.");
                var bardActorId = FflogsCacheJson.ReadInt(root, "bardActorId")
                    ?? throw new InvalidDataException($"{path} line {index + 1}: missing bardActorId.");
                var rank = FflogsCacheJson.ReadInt(root, "rank") ?? 0;
                var keys = new HashSet<(long Bucket, uint Ability)>();
                if (root.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
                {
                    foreach (var action in actions.EnumerateArray())
                    {
                        if (action.ValueKind != JsonValueKind.Object)
                            continue;
                        var kind = FflogsCacheJson.ReadString(action, "kind");
                        if (kind is not ("gcd" or "ogcd"))
                            continue;
                        if (!action.TryGetProperty("mapped", out var mapped)
                            || mapped.ValueKind != JsonValueKind.True)
                        {
                            continue;
                        }

                        var time = FflogsCacheJson.ReadLong(action, "t");
                        var ability = FflogsCacheJson.ReadUInt(action, "id");
                        if (time is { } at && ability is { } id)
                            keys.Add((FflogsCacheJson.FloorDiv100(at), id));
                    }
                }

                rows.Add(new FflogsReferenceSequence(
                    ReportCode: reportCode,
                    FightId: fightId,
                    BardActorId: bardActorId,
                    Rank: rank,
                    Player: FflogsCacheJson.ReadString(root, "player") ?? string.Empty,
                    Server: FflogsCacheJson.ReadString(root, "server") ?? string.Empty,
                    BossActorId: FflogsCacheJson.ReadLong(root, "bossActorId"),
                    DurationMs: FflogsCacheJson.ReadLong(root, "durationMs") ?? 0,
                    Kill: FflogsCacheJson.ReadBool(root, "kill") ?? false,
                    ActionKeys: keys));
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"{path} line {index + 1} is not valid JSON.", exception);
            }
        }

        return rows;
    }
}

/// <summary>一份参考 parse 的身份与人类动作键（100ms 桶 + ability guid）。</summary>
public sealed record FflogsReferenceSequence(
    string ReportCode,
    int FightId,
    int BardActorId,
    int Rank,
    string Player,
    string Server,
    long? BossActorId,
    long DurationMs,
    bool Kill,
    IReadOnlySet<(long Bucket, uint Ability)> ActionKeys);
