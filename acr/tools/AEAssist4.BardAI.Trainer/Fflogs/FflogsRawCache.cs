using System.Globalization;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `artifacts/fflogs/v2/&lt;code&gt;/f&lt;id&gt;/` 的读写。缓存是这条通道的核心：配额是点数制，跑第二次必须一个请求都不发。
/// 布局 `meta.json` / `actors.json` / `events.jsonl`，缺一个就当没有缓存（半份数据比没有数据危险）。
/// 写是原子的：先 `.tmp` 再 `Move(overwrite)`，不会留下截断的 jsonl。
/// </summary>
public sealed class FflogsRawCache
{
    private const string MetaFileName = "meta.json";
    private const string ActorsFileName = "actors.json";
    private const string EventsFileName = "events.jsonl";

    // `meta.json` / `actors.json` 给人看，缩进两格；`WriteIndented` 不进共享选项，因为 JSONL 必须一行一条。
    private static readonly JsonSerializerOptions IndentedJsonOptions = new(FflogsPayload.JsonOptions)
    {
        WriteIndented = true,
    };


    public FflogsRawCache(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    public string Root { get; }

    /// <summary>一份数据集落盘的目录。`code` 只允许字母数字，别让拼错的 code 变成路径穿越。</summary>
    public string DirectoryFor(string reportCode, int fightId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportCode);
        for (var index = 0; index < reportCode.Length; index++)
        {
            if (!char.IsAsciiLetterOrDigit(reportCode[index]))
                throw new ArgumentException($"Report code must be alphanumeric: \"{reportCode}\".", nameof(reportCode));
        }

        return Path.Combine(Root, reportCode, "f" + fightId.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>读一份完整的数据集；缺文件返回 null。</summary>
    public FflogsCachedDataset? Read(string reportCode, int fightId)
    {
        var directory = DirectoryFor(reportCode, fightId);
        var metaPath = Path.Combine(directory, MetaFileName);
        var actorsPath = Path.Combine(directory, ActorsFileName);
        var eventsPath = Path.Combine(directory, EventsFileName);
        if (!File.Exists(metaPath) || !File.Exists(actorsPath) || !File.Exists(eventsPath))
            return null;

        var meta = JsonSerializer.Deserialize<FflogsDatasetMeta>(File.ReadAllText(metaPath), FflogsPayload.JsonOptions)
            ?? throw new InvalidDataException($"Cannot decode {metaPath}.");

        var actors = JsonSerializer.Deserialize<List<FflogsActor>>(File.ReadAllText(actorsPath), FflogsPayload.JsonOptions)
            ?? [];

        var events = new List<FflogsEvent>(meta.EventCount);
        var line = 0;
        foreach (var text in File.ReadLines(eventsPath))
        {
            line++;
            if (string.IsNullOrWhiteSpace(text))
                continue;

            FflogsEvent item;
            try
            {
                item = JsonSerializer.Deserialize<FflogsEvent>(text, FflogsPayload.JsonOptions)
                    ?? throw new InvalidDataException($"Cannot decode {eventsPath}:{line}.");
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"Cannot decode {eventsPath}:{line}: {exception.Message}", exception);
            }

            events.Add(item.Validate(line, text));
        }

        return new FflogsCachedDataset(meta, actors, events);
    }

    /// <summary>写一份数据集，返回落盘目录。已存在则整份覆盖（`--refresh` 的语义）。</summary>
    public string Write(FflogsCachedDataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);

        var directory = DirectoryFor(dataset.Meta.ReportCode, dataset.Meta.FightId);
        Directory.CreateDirectory(directory);

        WriteAtomically(
            Path.Combine(directory, MetaFileName),
            JsonSerializer.Serialize(dataset.Meta, IndentedJsonOptions));

        WriteAtomically(
            Path.Combine(directory, ActorsFileName),
            JsonSerializer.Serialize(dataset.Actors, IndentedJsonOptions));

        var eventsPath = Path.Combine(directory, EventsFileName);
        var temp = eventsPath + ".tmp";
        // `events.jsonl` 是 JSONL：用不缩进的共享选项，缩进会把一条事件拆成多行。
        using (var writer = new StreamWriter(temp, append: false))
        {
            for (var index = 0; index < dataset.Events.Count; index++)
                writer.WriteLine(JsonSerializer.Serialize(dataset.Events[index], FflogsPayload.JsonOptions));
        }

        File.Move(temp, eventsPath, overwrite: true);
        return directory;
    }

    private static void WriteAtomically(string path, string content)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, content);
        File.Move(temp, path, overwrite: true);
    }
}
