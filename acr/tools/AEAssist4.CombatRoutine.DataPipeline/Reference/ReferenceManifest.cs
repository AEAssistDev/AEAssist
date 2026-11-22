namespace AEAssist4.CombatRoutine.DataPipeline.Reference;

/// <summary>
/// 参考集清单（`data reference` 的产物，`manifest.json`）：把一份 `reference-sequences.jsonl`
/// 的事实钉成一份可 diff 的机读记录——多少份 parse、多少条动作、各自落在哪个 kind、
/// 哪些 guid 没进动作表（以及各自出现几次）、每份 parse 的身份与未映射条数。
///
/// <para>
/// 它回答"这份参考集是哪一份"：只靠目录名对不上，靠人眼复核也复现不了。
/// 清单记两件本工程能自己算出来的事：`factsHash`（facts.json 自报的哈希，来源可追）与
/// `actionTableHash`（本工具自己对 (id, kind) 表算的 SHA-256，可复算）。
/// </para>
/// <para>
/// 两者都不等于 `MechanicsProfileHash`：那个哈希把前提、施加状态、量谱效果全串进去，
/// 本工程只允许 BCL、读不到技能表。混用会把"参考集身份"与"机制 profile 身份"搅在一起。
/// </para>
/// </summary>
public sealed class ReferenceManifest
{
    /// <summary>清单 schema 名（与序列行的 schema 同一个名字）。</summary>
    public const string SchemaName = "fflogs-bard-refseq";

    /// <summary>清单版本。2 记 `factsHash` 与 `actionTableHash`。</summary>
    public const int SchemaVersion = 2;

    /// <summary>schema 名。</summary>
    public string Schema { get; init; } = SchemaName;

    /// <summary>schema 版本。</summary>
    public int Version { get; init; } = SchemaVersion;

    /// <summary>参考集名（`reference` / `reference-101` / …），来自目录名。</summary>
    public string Set { get; init; } = string.Empty;

    /// <summary>分类所用的 facts.json 的源路径（相对仓库根或绝对，由调用方给）。</summary>
    public string FactsPath { get; init; } = string.Empty;

    /// <summary>facts.json 自报的 `factsHash`（空 = 文件里没有这一栏）。</summary>
    public string FactsHash { get; init; } = string.Empty;

    /// <summary>facts.json 自报的 `gameVersion`（空 = 文件里没有这一栏）。</summary>
    public string GameVersion { get; init; } = string.Empty;

    /// <summary>本工具对动作表 (id, kind) 算的 SHA-256（可复算；不是 `MechanicsProfileHash`）。</summary>
    public string ActionTableHash { get; init; } = string.Empty;

    /// <summary>动作表里的动作条数。</summary>
    public int ActionsInTable { get; init; }

    /// <summary>parse 份数。</summary>
    public int Parses { get; init; }

    /// <summary>动作总条数。</summary>
    public int Actions { get; init; }

    /// <summary>gcd 条数。</summary>
    public int GcdActions { get; init; }

    /// <summary>ogcd 条数。</summary>
    public int OgcdActions { get; init; }

    /// <summary>item 条数。</summary>
    public int ItemActions { get; init; }

    /// <summary>unknown 条数。</summary>
    public int UnknownActions { get; init; }

    /// <summary>`mapped=true` 的条数。</summary>
    public int MappedActions { get; init; }

    /// <summary>诗人死亡次数总和（参考侧 KPI 会跳过有死亡的 parse，这个数是原因之一）。</summary>
    public int Deaths { get; init; }

    /// <summary>逐 guid 的出现次数与分类（按 count 降序、同数按 id 升序）。</summary>
    public List<GuidRow> GuidHistogram { get; init; } = [];

    /// <summary>逐 parse 的身份与规模（按序列文件顺序）。</summary>
    public List<ParseRow> PerParse { get; init; } = [];

    /// <summary>一个 guid 的统计。</summary>
    public sealed class GuidRow
    {
        /// <summary>游戏内动作 id。</summary>
        public long Id { get; init; }

        /// <summary>日志里第一次见到的显示名（只给人看；同一 guid 跨语言可能不同）。</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>`gcd` / `ogcd` / `item` / `unknown`。</summary>
        public string Kind { get; init; } = string.Empty;

        /// <summary>是否在动作表里。</summary>
        public bool Mapped { get; init; }

        /// <summary>出现次数。</summary>
        public int Count { get; init; }
    }

    /// <summary>一份 parse 的统计。</summary>
    public sealed class ParseRow
    {
        /// <summary>榜名次（0 = 不知道）。</summary>
        public int Rank { get; init; }

        /// <summary>玩家名。</summary>
        public string Player { get; init; } = string.Empty;

        /// <summary>报告 code。</summary>
        public string ReportId { get; init; } = string.Empty;

        /// <summary>报告内 fight id。</summary>
        public int FightId { get; init; }

        /// <summary>fight 时长（毫秒）。</summary>
        public long DurationMs { get; init; }

        /// <summary>动作条数。</summary>
        public int Actions { get; init; }

        /// <summary>`mapped=false` 的条数（含道具与表外动作）。</summary>
        public int UnmappedActions { get; init; }

        /// <summary>诗人死亡次数。</summary>
        public int Deaths { get; init; }
    }
}
