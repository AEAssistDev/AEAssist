using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `reference-sequences.jsonl` 的一行：**归一化后的参考循环**（`fflogs-v2-import` 的输出，schema
/// <see cref="FflogsSequenceImporter.Schema"/>）。一行一个 parse，按 rank 升序。
///
/// `kind` 由 guid 对模拟器技能表（`SimulatedActionSpecs.BardDefaults`）查出：
/// `gcd`/`ogcd` = 表内真实技能；`item` = 大 guid 道具（**爆发药**，如 34603667，不在技能表）；
/// `unknown` = 表内没有的小 guid（如冲刺 3——通用/职能动作不在诗人表里）。
/// `mapped=false` 的行**原样保留**，不删：删不删是消费者的决定（模仿学习只取 gcd/ogcd，
/// 评测基线重放时 item 走道具轴、unknown 直接跳过）。
///
/// `target` 是分类不是 id：`boss`（该 parse 的众数敌对目标）/ `boss2`（`actors.json` 里
/// 另一个 `subType == "Boss"` 的 actor，双 boss 副本才有）/ `self`（= bardActorId，
/// 歌与自施）/ `party`（其他 actor，含负 targetID 的 AoE 环境落点）/ `none`（无目标事件）。
/// FFLogs 的 actor id 跨报告不稳定，存分类才可比。
///
/// **`boss2` 单独一档**：只有 boss/self/party/none 时"打到第二个 boss"与"打到小怪"会混成同一个 `party`，
/// 而 m2s 实测 27.7 % 的施法打在另一个 boss 上（见 `FflogsSequenceImporter.ClassifyTarget`）。
/// 它只影响参考序列的**标注**，不改任何已冻结的读数——重放仍按动作定义选目标格。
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

        /// <summary>
        /// 日志里的**原始**目标 actor id（0 = 未知，负数是环境/AoE 哨兵）。
        ///
        /// <para>
        /// <see cref="Target"/> 是归桶后的字符串，`party` 一个桶里装着**所有**小怪。60 份 parse 的小怪
        /// DoT 窗口按 actor 数：1 个覆盖 83.6 %、2 个 96.7 %、3 个 100 %——只靠桶名，重放分辨不出
        /// "这条 DoT 打在哪个小怪身上"，只能全部塞进同一个落点，那就是 add 之间互相合并。
        /// 这一列让重放按**真实 actor** 分配落点（§53）。
        /// </para>
        /// <para>旧的 `reference-sequences.jsonl` 没有这一列，反序列化后是 0，重放退回"单落点"行为。</para>
        /// </summary>
        public long ActorTarget { get; init; }
    }
}
