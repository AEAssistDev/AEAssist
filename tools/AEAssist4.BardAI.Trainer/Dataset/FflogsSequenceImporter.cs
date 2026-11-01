using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// FFLogs 施法序列的公共归一器：把 v2 数据集对照模拟器技能表归一成参考循环数据集的最后一行形状
/// `FflogsReferenceSequence`（`reference-sequences.jsonl`，一行一个 parse，按 rank 升序）。
///
/// 为什么在 C# 里做而不是在下载脚本里做：`kind`/`mapped` 要查 `SimulatedActionSpecs.BardDefaults`
/// （只有这边有技能表），输出要守 Dataset 的确定性口径（无时间戳、同输入同字节）。
/// v1 的 `fflogs-import` 子命令已删除；这份归一逻辑由 v2 导入、重放/评测与 `fflogs-v2-schedule` 草稿共用。
/// </summary>
public static class FflogsSequenceImporter
{
    /// <summary>输出 schema 名（行数据沿用）。</summary>
    public const string Schema = "fflogs-bard-refseq";

    /// <summary>参考循环数据集的默认目录（相对仓库根；benchmark 命令的默认输入）。</summary>
    public const string DefaultOutDir = "artifacts/fflogs/reference";

    /// <summary>JSONL 文件名。</summary>
    public const string SequencesFileName = "reference-sequences.jsonl";

    // 落盘共用的序列化参数：camelCase、不省略 null、单行 JSON。
    // **单行是硬要求**：`reference-sequences.jsonl` 一行一个 parse，缩进会把一条 parse 拆成多行，
    // `ReadSequences`（以及任何按行处理的消费者）就再也读不回来。
    // 没有时间戳、没有字典遍历顺序依赖；同样的输入得到同样的字节。
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false,
    };

    /// <summary>
    /// 道具 guid 的下界：FFLogs 的物品 id 都在一百万以上（爆发药 34603667），技能表全是五位数以下。
    /// 这是**判据**不是名单——新版本换爆发药不用改代码。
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
    /// 模拟器技能表按 `ActionId` 建索引（表键唯一；同 id 重复声明是表自己的 bug，覆盖即可见）。
    /// 草稿与 v2 导入共用这一份：两边对"gcd/ogcd/item/unknown"必须给同一个答案。
    /// </summary>
    internal static Dictionary<uint, SimulatedActionSpec> SpecTable()
    {
        var specs = new Dictionary<uint, SimulatedActionSpec>();
        foreach (var spec in SimulatedActionSpecs.BardDefaults)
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
    /// target actor id → 分类。boss 是"非自施 target 的众数"（并列取 id 小的，确定性）。
    ///
    /// <para>
    /// **`boss2` 是 2026-10-31 补的**。此前只有 `boss` / `self` / `party` / `none` 四档，
    /// 于是"打到第二个 boss"与"打到小怪"混成同一个 `party`，而 m2s 正是双 boss 交替的副本。
    /// 只拆出 `boss2` 而不拆 `add`：`subType` 里 `NPC` 同时装着"Watery Grave 这类小怪"与
    /// "Environment"（负 targetID 的 AoE 落点），没有可靠判据能把两者分开，**不猜**。
    /// 计划 §5.6 曾把这个混同记成"要真做双 target 必须先解决的前置问题"，但那个前提本身不成立：
    /// `actors.json` 里本来就带 `subType`，`FidelityLogEvents.ReadBossActors` 早就在读它。
    /// 实测 m2s 21 份 parse 的 8303 次施法：众数 boss 43.3 %、**另一个 boss 27.7 %**、环境/NPC 23.9 %、
    /// 自施 5.1 % ⇒ 混在一起的那 27.7 % 是一个真实且不小的量，不是可以忽略的噪声。
    /// </para>
    /// <para>
    /// `bossActors` 是 `actors.json` 里 `subType == "Boss"` 的全部 actor id（可含众数 boss 自己）。
    /// 传 `null` 表示"没有这份清单"（草稿通道/旧调用方），此时退回旧的四档分类——**不猜**。
    ///
    /// <para>
    /// **负 targetID 归 `party`**（环境落点，不是 actor）。实测它们全是 AoE（死亡箭雨 / Ladonsbite /
    /// Shadowbite / Apex Arrow …），`actors.json` 里的 `id=-1 name=Environment` 是 FFLogs 表示
    /// "这一发没有单一目标"的哨兵，硬塞进某个 boss 会让方向完全错。
    /// </para>
    /// </para>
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

    // JSONL 写法与 TrajectoryJsonl.Write 同一口径：覆盖写、`\n` 行尾、UTF-8 无 BOM。
    // 草稿与 v2 导入共用：两边落盘的字节形状必须一样，否则下游读同一份数据会有两种解析结果。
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
