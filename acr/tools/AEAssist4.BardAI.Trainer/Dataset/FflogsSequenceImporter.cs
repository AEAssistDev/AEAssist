using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// FFLogs 施法序列的公共归一器：把 v2 数据集对照模拟器技能表归一成 `FflogsReferenceSequence`
/// （`reference-sequences.jsonl`，一行一个 parse，按 rank 升序）。
/// 由 v2 导入、重放/评测与 `fflogs-v2-schedule` 草稿共用；输出守 Dataset 的确定性口径（无时间戳、同输入同字节）。
/// </summary>
public static class FflogsSequenceImporter
{
    /// <summary>输出 schema 名（行数据沿用）。</summary>
    public const string Schema = "fflogs-bard-refseq";

    /// <summary>参考循环数据集的默认目录（相对仓库根；benchmark 命令的默认输入）。</summary>
    public const string DefaultOutDir = "artifacts/fflogs/reference";

    /// <summary>JSONL 文件名。</summary>
    public const string SequencesFileName = "reference-sequences.jsonl";

    // 落盘共用的序列化参数：camelCase、不省略 null、单行。单行是硬要求——`reference-sequences.jsonl` 一行一个 parse，
    // 缩进会把一条 parse 拆成多行，按行处理的消费者就再也读不回来。无时间戳、无字典顺序依赖，同输入同字节。
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false,
    };

    /// <summary>
    /// 道具 guid 的下界：FFLogs 的物品 id 都在一百万以上（爆发药 34603667），技能表全是五位数以下。
    /// 这是判据不是名单——新版本换爆发药不用改代码。
    /// </summary>
    internal const long ItemGuidFloor = 1_000_000;

    /// <summary>读回 JSONL（测试与下游消费者共用；空行跳过，坏行当场抛）。</summary>
    public static IReadOnlyList<FflogsReferenceSequence> ReadSequences(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var rows = new List<FflogsReferenceSequence>();
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            rows.Add(JsonSerializer.Deserialize<FflogsReferenceSequence>(line, JsonOptions)
                     ?? throw new InvalidDataException($"Empty reference-sequence row in '{path}'."));
        }

        return rows;
    }

    /// <summary>
    /// <summary>模拟器技能表按 `ActionId` 建索引（同 id 重复声明时后者胜出）。草稿与 v2 导入共用这一份。</summary>
    internal static Dictionary<uint, SimulatedActionSpec> SpecTable()
    {
        var specs = new Dictionary<uint, SimulatedActionSpec>();
        foreach (var spec in BardActionTable.BardDefaults)
            specs[spec.ActionId] = spec;
        return specs;
    }

    /// <summary>guid → (kind, mapped)。表内按声明类别；表外按 <see cref="ItemGuidFloor"/> 分 item/unknown。</summary>
    internal static (string Kind, bool Mapped) Classify(long guid, IReadOnlyDictionary<uint, SimulatedActionSpec> specs)
    {
        if (guid is > 0 and <= uint.MaxValue && specs.TryGetValue((uint)guid, out var spec))
        {
            var kind = spec.Kind switch
            {
                SimulatedActionKind.Gcd => "gcd",
                SimulatedActionKind.Ogcd => "ogcd",
                SimulatedActionKind.Item => "item",
                SimulatedActionKind.Potion => "potion",
                _ => "unknown",
            };
            return (kind, true);
        }

        return (guid >= ItemGuidFloor ? "item" : "unknown", false);
    }

    /// <summary>
    /// target actor id → 分类。boss 是「非自施 target 的众数」（并列取 id 小的，确定性）。
    /// `boss2` 单独一档：否则「打到第二个 boss」与「打到小怪」混成同一个 `party`（m2s 是双 boss 交替的副本）。
    /// 不拆 `add`：`subType` 里 `NPC` 同时装着 Watery Grave 这类小怪与 Environment，没有可靠判据能把两者分开。
    /// `bossActors` 为 null 表示没有这份清单（草稿通道/旧调用方），此时退回四档分类。
    /// 负 targetID 归 `party`：`actors.json` 里的 `id=-1 name=Environment` 是「这一发没有单一目标」的哨兵。
    /// </summary>
    internal static string ClassifyTarget(
        long? target,
        int bardActorId,
        int bossActorId,
        IReadOnlySet<long>? bossActors = null)
    {
        if (target is null or 0)
            return "none";
        if (target == bardActorId)
            return "self";
        if (bossActorId != 0 && target == bossActorId)
            return "boss";
        if (bossActors is not null && bossActors.Contains(target.Value))
            return "boss2";
        return "party";
    }

    /// <summary>boss actor id = 非自施 target 的众数；v2 的 cast 事件用这一条规则。</summary>
    internal static int ComputeBossActorId(IReadOnlyList<long?> targets, int bardActorId)
    {
        var counts = new SortedDictionary<long, int>();
        foreach (var target in targets)
        {
            if (target is null or 0 || target == bardActorId)
                continue;
            counts.TryGetValue(target.Value, out var count);
            counts[target.Value] = count + 1;
        }

        var best = 0L;
        var bestCount = 0;
        foreach (var (actorId, count) in counts)
        {
            // SortedDictionary 升序 + 严格大于：并列时天然取 id 小的。
            if (count > bestCount)
            {
                best = actorId;
                bestCount = count;
            }
        }

        return (int)best;
    }

    // JSONL 写法与 TrajectoryJsonl.Write 同一口径：覆盖写、`\n` 行尾、UTF-8 无 BOM；草稿与 v2 导入共用，落盘字节必须一样。
    internal static void WriteJsonl(string path, IReadOnlyList<FflogsReferenceSequence> rows)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        using var writer = new StreamWriter(fullPath, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            NewLine = "\n",
        };
        foreach (var row in rows)
            writer.WriteLine(JsonSerializer.Serialize(row, JsonOptions));
    }
}
