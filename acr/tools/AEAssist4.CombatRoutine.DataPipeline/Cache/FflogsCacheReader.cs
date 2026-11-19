using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Cache;

/// <summary>
/// v2 缓存的身份读取器：`meta.json` 给 `(reportCode, fightId, startTime, durationMs, bardActorId, eventCount)`，
/// `actors.json` 给 `(id, gameID, name, subType)`。只读这两个文件，不碰 `.token.json`，不联网。
/// 缺必需字段或坏 JSON 一律抛 `InvalidDataException`（带来源路径），不猜默认值。
/// </summary>
public static class FflogsCacheReader
{
    /// <summary>读一份 `meta.json`；`reportCode` / `fightId` / `startTime` 缺失即坏数据。</summary>
    public static FflogsCacheMeta ReadMeta(string path, string origin)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{origin}: root must be an object.");

            var reportCode = FflogsCacheJson.ReadString(root, "reportCode")
                ?? throw new InvalidDataException($"{origin}: missing reportCode.");
            var fightId = FflogsCacheJson.ReadInt(root, "fightId")
                ?? throw new InvalidDataException($"{origin}: missing fightId.");
            var startTime = FflogsCacheJson.ReadLong(root, "startTime")
                ?? throw new InvalidDataException($"{origin}: missing startTime.");
            var endTime = FflogsCacheJson.ReadLong(root, "endTime") ?? 0;
            var durationMs = FflogsCacheJson.ReadLong(root, "durationMs") ?? 0;
            return new FflogsCacheMeta(
                reportCode,
                fightId,
                FflogsCacheJson.ReadString(root, "realm") ?? string.Empty,
                FflogsCacheJson.ReadString(root, "fightName") ?? string.Empty,
                startTime,
                endTime,
                durationMs,
                FflogsCacheJson.ReadInt(root, "bardActorId") ?? 0,
                FflogsCacheJson.ReadBool(root, "kill") ?? false,
                FflogsCacheJson.ReadString(root, "fetchedAtUtc"),
                FflogsCacheJson.ReadInt(root, "eventCount") ?? 0,
                FflogsCacheJson.ReadInt(root, "requests") ?? 0);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{origin}: not valid JSON.", exception);
        }
    }

    /// <summary>读一份 `actors.json`；根不是数组即坏数据，元素缺字段按 0 / 空串保留。</summary>
    public static IReadOnlyList<FflogsCacheActor> ReadActors(string path, string origin)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"{origin}: root must be an array.");

            var actors = new List<FflogsCacheActor>();
            foreach (var actor in document.RootElement.EnumerateArray())
            {
                if (actor.ValueKind != JsonValueKind.Object)
                    continue;
                actors.Add(new FflogsCacheActor(
                    FflogsCacheJson.ReadLong(actor, "id") ?? 0,
                    FflogsCacheJson.ReadInt(actor, "gameID") ?? 0,
                    FflogsCacheJson.ReadString(actor, "name") ?? string.Empty,
                    FflogsCacheJson.ReadString(actor, "subType") ?? string.Empty));
            }

            return actors;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{origin}: not valid JSON.", exception);
        }
    }
}

/// <summary>`meta.json` 的身份子集：缓存自称是哪一场，以及下载时的请求记账（`eventCount` 用于完整性对账）。</summary>
public sealed record FflogsCacheMeta(
    string ReportCode,
    int FightId,
    string Realm,
    string FightName,
    long StartTime,
    long EndTime,
    long DurationMs,
    int BardActorId,
    bool Kill,
    string? FetchedAtUtc,
    int EventCount,
    int Requests);

/// <summary>`actors.json` 的一条：`subType` 用来区分 Boss / 队友 / Environment。</summary>
public sealed record FflogsCacheActor(long Id, int GameId, string Name, string SubType);
