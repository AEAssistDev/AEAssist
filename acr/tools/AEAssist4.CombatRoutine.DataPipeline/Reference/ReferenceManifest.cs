namespace AEAssist4.CombatRoutine.DataPipeline.Reference;

/// <summary>
/// 参考集清单（`data reference` 的产物，`manifest.json`）：把一份 `reference-sequences.jsonl` 的事实钉成可 diff 的机读记录。
/// `factsHash` 是 facts.json 自报的哈希，`actionTableHash` 是本工具对 (id, kind) 表算的 SHA-256（可复算）；
/// 两者都不是 `MechanicsProfileHash`（那个把前提、施加状态、量谱效果全串进去），不可混用。
/// </summary>
public sealed class ReferenceManifest
{
    /// <summary>清单 schema 名（与序列行的 schema 同一个名字）。</summary>
    public const string SchemaName = "fflogs-bard-refseq";

    /// <summary>清单版本。2 记 `factsHash` 与 `actionTableHash`。</summary>
    public const int SchemaVersion = 2;

    public string Schema { get; init; } = SchemaName;

    public int Version { get; init; } = SchemaVersion;

    /// <summary>参考集名（`reference` / `reference-101` / …），来自目录名。</summary>
    public string Set { get; init; } = string.Empty;

    /// <summary>分类所用的 facts.json 的源路径（相对仓库根或绝对，由调用方给）。</summary>
    public string FactsPath { get; init; } = string.Empty;

    /// <summary>facts.json 自报的 `factsHash`（空 = 文件里没有这一栏）。</summary>
    public string FactsHash { get; init; } = string.Empty;

    /// <summary>facts.json 自报的 `gameVersion`（空 = 文件里没有这一栏）。</summary>
    public string GameVersion { get; init; } = string.Empty;

    /// <summary>本工具对动作表 (id, kind) 算的 SHA-256（不是 `MechanicsProfileHash`）。</summary>
    public string ActionTableHash { get; init; } = string.Empty;

    public int ActionsInTable { get; init; }

    public int Parses { get; init; }

    public int Actions { get; init; }

    public int GcdActions { get; init; }

    public int OgcdActions { get; init; }

    public int ItemActions { get; init; }

    public int UnknownActions { get; init; }

    public int MappedActions { get; init; }

    /// <summary>诗人死亡次数总和（参考侧 KPI 会跳过有死亡的 parse）。</summary>
    public int Deaths { get; init; }

    /// <summary>逐 guid 的出现次数与分类（按 count 降序、同数按 id 升序）。</summary>
    public List<GuidRow> GuidHistogram { get; init; } = [];

    public List<ParseRow> PerParse { get; init; } = [];

    /// <summary>一个 guid 的统计。</summary>
    public sealed class GuidRow
    {
        public long Id { get; init; }

        /// <summary>日志里第一次见到的显示名（只给人看；同一 guid 跨语言可能不同）。</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>`gcd` / `ogcd` / `item` / `unknown`。</summary>
        public string Kind { get; init; } = string.Empty;

        /// <summary>是否在动作表里。</summary>
        public bool Mapped { get; init; }

        public int Count { get; init; }
    }

    /// <summary>一份 parse 的统计。</summary>
    public sealed class ParseRow
    {
        /// <summary>榜名次（0 = 不知道）。</summary>
        public int Rank { get; init; }

        public string Player { get; init; } = string.Empty;

        public string ReportId { get; init; } = string.Empty;

        public int FightId { get; init; }

        /// <summary>fight 时长（毫秒）。</summary>
        public long DurationMs { get; init; }

        /// <summary>动作条数。</summary>
        public int Actions { get; init; }

        /// <summary>`mapped=false` 的条数（含道具与表外动作）。</summary>
        public int UnmappedActions { get; init; }

        public int Deaths { get; init; }
    }
}
