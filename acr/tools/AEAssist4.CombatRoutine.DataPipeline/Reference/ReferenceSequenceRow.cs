using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.CombatRoutine.DataPipeline.Facts;

namespace AEAssist4.CombatRoutine.DataPipeline.Reference;

/// <summary>
/// `reference-sequences.jsonl` 的一行：归一化后的参考循环。键名与键序照 Trainer 侧 `FflogsReferenceSequence` 逐字对齐，两边落盘形状必须一样。
/// `kind` 由 guid 对 <see cref="FactsActionTable"/> 查出：`gcd`/`ogcd` = 表内真实技能，`item` = 大 guid 道具，`unknown` = 表内没有的小 guid。
/// `mapped=false` 的行原样保留，删不删由消费者决定；`actorTarget` 保留原始 target id，供重放按真实 actor 分配 DoT 落点。
/// </summary>
public sealed record ReferenceSequenceRow
{
    /// <summary>榜名次（1 起）；离线归一不知道名次时写 0。</summary>
    public int Rank { get; init; }

    public string Player { get; init; } = string.Empty;

    /// <summary>服务器名；v2 缓存没有这一栏时写空串。</summary>
    public string Server { get; init; } = string.Empty;

    /// <summary>客户端版本号；v2 缓存没有这一栏时写 0。</summary>
    public double Patch { get; init; }

    public string ReportId { get; init; } = string.Empty;

    public int FightId { get; init; }

    public int BardActorId { get; init; }

    /// <summary>该 parse 的 boss actor id（非自施 target 的众数；0 = 整场没有对敌施法）。</summary>
    public int BossActorId { get; init; }

    /// <summary>active DPS；离线归一不知道就写 0（与 v2 通道同口径）。</summary>
    [JsonPropertyName("aDPS")]
    public double ADps { get; init; }

    [JsonPropertyName("rDPS")]
    public double RDps { get; init; }

    /// <summary>fight 时长（毫秒）。</summary>
    public long DurationMs { get; init; }

    /// <summary>是否击杀；老缓存没有这一栏时按 false，不猜成击杀。</summary>
    public bool Kill { get; init; }

    /// <summary>归一化施法序列（按 `t` 升序）。</summary>
    public List<ReferenceSequenceAction> Actions { get; init; } = [];

    /// <summary>停手窗口；离线归一为保留键形状而写空数组。</summary>
    public List<ReferenceSequenceDowntime> DowntimeWindows { get; init; } = [];

    public List<ReferenceSequenceDeath> Deaths { get; init; } = [];

    /// <summary>一次归一化后的施法。</summary>
    public sealed record ReferenceSequenceAction
    {
        /// <summary>相对战斗开始的毫秒。</summary>
        public long T { get; init; }

        /// <summary>游戏内动作 id（道具是大数）。</summary>
        public long Id { get; init; }

        /// <summary>报告客户端语言的显示名（判定一律按 <see cref="Id"/>）。</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>`gcd` / `ogcd` / `item` / `unknown`。</summary>
        public string Kind { get; init; } = string.Empty;

        /// <summary>guid 是否在 facts.json 的动作表里。</summary>
        public bool Mapped { get; init; }

        /// <summary>`boss` / `boss2` / `self` / `party` / `none`。</summary>
        public string Target { get; init; } = string.Empty;

        /// <summary>日志里的原始目标 actor id（0 = 未知，负数是环境/AoE 哨兵）。</summary>
        public long ActorTarget { get; init; }
    }

    /// <summary>一个停手窗口（键形状与 Trainer 侧一致；离线归一不产出内容）。</summary>
    public sealed record ReferenceSequenceDowntime
    {
        /// <summary>窗口起点（相对毫秒）。</summary>
        public long From { get; init; }

        public long To { get; init; }

        public long Ms { get; init; }

        /// <summary>窗口前 / 后一个动作的显示名。</summary>
        public string Before { get; init; } = string.Empty;

        public string After { get; init; } = string.Empty;
    }

    /// <summary>一次死亡。</summary>
    public sealed record ReferenceSequenceDeath
    {
        /// <summary>相对毫秒。</summary>
        public long T { get; init; }
    }
}

/// <summary>`reference-sequences.jsonl` 的写入口。单行是硬要求（下游按行读），行尾 `\n`，UTF-8 无 BOM。</summary>
public static class ReferenceSequenceWriter
{
    /// <summary>与 Trainer 侧 `FflogsSequenceImporter.JsonOptions` 同一口径。</summary>
    private static readonly JsonSerializerOptions RowJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false,
    };

    /// <summary>覆盖写整份 JSONL。</summary>
    public static void Write(string path, IReadOnlyList<ReferenceSequenceRow> rows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(rows);

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var builder = new StringBuilder(rows.Count * 4096);
        for (var index = 0; index < rows.Count; index++)
            builder.Append(JsonSerializer.Serialize(rows[index], RowJsonOptions)).Append('\n');

        File.WriteAllText(fullPath, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }
}
