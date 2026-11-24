using System.Text.Json.Serialization;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `reference-sequences.jsonl` 的一行：归一化后的参考循环（`fflogs-v2-import` 的输出，schema
/// <see cref="FflogsSequenceImporter.Schema"/>）。一行一个 parse，按 rank 升序。
///
/// `kind` 由 guid 对模拟器技能表（`BardActionTable.BardDefaults`）查出：`gcd`/`ogcd` 是表内真实技能、
/// `item` 是大 guid 道具（爆发药）、`unknown` 是表内没有的小 guid；`mapped=false` 的行原样保留，删不删由消费者决定。
/// `target` 是分类不是 id：`boss` / `boss2` / `self` / `party` / `none`；FFLogs 的 actor id 跨报告不稳定，存分类才可比。
/// `boss2` 单独一档：否则「打到第二个 boss」与「打到小怪」会混成同一个 `party`。
/// </summary>
public sealed record FflogsReferenceSequence
{
    /// <summary>榜名次（1 起）。</summary>
    public int Rank { get; init; }

    /// <summary>玩家名（原文保留）。</summary>
    public string Player { get; init; } = string.Empty;

    /// <summary>服务器名。</summary>
    public string Server { get; init; } = string.Empty;

    /// <summary>客户端版本号。</summary>
    public double Patch { get; init; }

    /// <summary>FFLogs 报告 code（回溯原始数据用）。</summary>
    public string ReportId { get; init; } = string.Empty;

    /// <summary>报告内 fight id。</summary>
    public int FightId { get; init; }

    /// <summary>诗人的 actor id（源数据事实，保留）。</summary>
    public int BardActorId { get; init; }

    /// <summary>该 parse 的 boss actor id（非自施 target 的众数；0 = 整场没有对敌施法）。</summary>
    public int BossActorId { get; init; }

    /// <summary>active DPS。</summary>
    [JsonPropertyName("aDPS")]
    public double ADps { get; init; }

    /// <summary>rank DPS。</summary>
    [JsonPropertyName("rDPS")]
    public double RDps { get; init; }

    /// <summary>fight 时长（毫秒）。</summary>
    public long DurationMs { get; init; }

    /// <summary>是否击杀。</summary>
    public bool Kill { get; init; }

    /// <summary>归一化施法序列（按 `t` 升序，与源数据同序）。</summary>
    public List<ActionRow> Actions { get; init; } = [];

    /// <summary>源数据的停手窗口（&gt;4 秒的施法间隔，含个人失误；不做共识过滤——那是分析侧的事）。</summary>
    public List<FflogsParseFile.DowntimeWindow> DowntimeWindows { get; init; } = [];

    /// <summary>死亡时刻。</summary>
    public List<FflogsParseFile.Death> Deaths { get; init; } = [];

    /// <summary>一次归一化后的施法。</summary>
    public sealed record ActionRow
    {
        /// <summary>相对战斗开始的毫秒。</summary>
        public long T { get; init; }

        /// <summary>游戏内动作 id（= 模拟器 `ActionId`；道具是大数）。</summary>
        public long Id { get; init; }

        /// <summary>报告客户端语言的显示名（只给人看，判定一律按 <see cref="Id"/>）。</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>`gcd` / `ogcd` / `item` / `unknown`。</summary>
        public string Kind { get; init; } = string.Empty;

        /// <summary>guid 是否在 `BardDefaults` 技能表里。</summary>
        public bool Mapped { get; init; }

        /// <summary>`boss` / `boss2` / `self` / `party` / `none`。</summary>
        public string Target { get; init; } = string.Empty;

        /// <summary>日志里的原始目标 actor id（0 = 未知，负数是环境/AoE 哨兵）；重放按它给每个小怪分配落点。</summary>
        /// <remarks>旧数据没有这一列，反序列化后是 0，重放退回单落点行为。</remarks>
        public long ActorTarget { get; init; }
    }
}
