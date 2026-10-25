using System.Globalization;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `artifacts/fflogs/v2/&lt;code&gt;/f&lt;id&gt;/` 的读写。**缓存是这条通道的核心**：FFLogs 的配额
/// 是点数制，一份战斗几十个请求，跑第二次必须一个请求都不发。
///
/// 布局（见计划 §3.2）：`meta.json` / `actors.json` / `events.jsonl`。缺任何一个文件就当作
/// **没有缓存**（不做部分读取）——半份数据比没有数据危险，它会让探针得出"这个人只打了前 2 分钟"。
///
/// 写是原子的：先写 `.tmp` 再 `Move(overwrite)`。中途被打断时，目录里不会出现"看起来能读、
/// 其实是截断的"那份 jsonl。
/// </summary>
public sealed class FflogsRawCache
{
    private const string MetaFileName = "meta.json";
    private const string ActorsFileName = "actors.json";
    private const string EventsFileName = "events.jsonl";

    // `meta.json` / `actors.json` 是给人看、给 review 的文件：缩进两格。
    // **不能**把 `WriteIndented` 加进共享的 `FflogsPayload.JsonOptions`——那个选项也用于
    // `events.jsonl` 的逐行写出，而 JSONL 必须一行一条记录（见下面的 `Write`）。
    private static readonly JsonSerializerOptions IndentedJsonOptions = new(FflogsPayload.JsonOptions)
    {
        WriteIndented = true,
    };

    /// <summary>构造。</summary>
    /// <param name="root">缓存根目录（生产是 `artifacts/fflogs/v2`，测试给临时目录）。</param>
    public FflogsRawCache(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    /// <summary>缓存根目录。</summary>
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
        // `events.jsonl` 是 JSONL：**一行一个事件**，所以这里刻意用不缩进的共享选项——
        // 缩进会把一条事件拆成多行，`File.ReadLines` 的逐行解析立刻读到坏 JSON。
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
