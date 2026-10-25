using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `fflogs-v2-import` 复用的输入形状：单份 parse 文件的只读镜像（v2 导入只用其中的
/// `Death` / `DowntimeWindow` 两个嵌套类型；v1 下载/导入链已删除）。
/// 字段名照脚本输出**逐字**对齐（`reportID`/`aDPS` 这类混合大小写用 <see cref="JsonPropertyNameAttribute"/>
/// 点名），不改脚本的输出格式来迁就 C# 命名——脚本是下载侧的契约，这里是消费侧的镜像。
/// 所有时刻都是**相对战斗开始的毫秒**（脚本侧已减掉 fight 的 `start_time`）。
/// </summary>
public sealed record FflogsParseFile
{
    /// <summary>该 boss aDPS 榜上的名次（1 起）。</summary>
    [JsonPropertyName("rank")]
    public int Rank { get; init; }

    /// <summary>玩家名（国服原文，可能是中文/英文/日文）。</summary>
    [JsonPropertyName("player")]
    public string Player { get; init; } = string.Empty;

    /// <summary>服务器名。</summary>
    [JsonPropertyName("server")]
    public string Server { get; init; } = string.Empty;

    /// <summary>客户端版本号（如 7.5）。</summary>
    [JsonPropertyName("patch")]
    public double Patch { get; init; }

    /// <summary>FFLogs 报告 code。</summary>
    [JsonPropertyName("reportID")]
    public string ReportId { get; init; } = string.Empty;

    /// <summary>报告内的 fight id（URL 的 `?fight=N`）。</summary>
    [JsonPropertyName("fightID")]
    public int FightId { get; init; }

    /// <summary>这位诗人在报告里的 actor id（`sourceid`；自施技能的 `target` 也是它）。</summary>
    [JsonPropertyName("bardActorId")]
    public int BardActorId { get; init; }

    /// <summary>active DPS（榜的排序键）。</summary>
    [JsonPropertyName("aDPS")]
    public double ADps { get; init; }

    /// <summary>rank DPS。</summary>
    [JsonPropertyName("rDPS")]
    public double RDps { get; init; }

    /// <summary>fight 时长（毫秒，脚本取 `end_time - start_time`）。</summary>
    [JsonPropertyName("duration")]
    public long DurationMs { get; init; }

    /// <summary>与 <see cref="DurationMs"/> 同源（脚本写了两个键，保留兼容）。</summary>
    [JsonPropertyName("combatTime")]
    public long CombatTimeMs { get; init; }

    /// <summary>是否击杀（wipe 的 parse 不进 top 榜，但字段保留）。</summary>
    [JsonPropertyName("kill")]
    public bool Kill { get; init; }

    /// <summary>施法条数；必须等于 <see cref="Casts"/> 的长度（导入时校验）。</summary>
    [JsonPropertyName("castCount")]
    public int CastCount { get; init; }

    /// <summary>这位玩家的死亡时刻（空 = 全程存活）。</summary>
    [JsonPropertyName("deaths")]
    public List<Death> Deaths { get; init; } = [];

    /// <summary>脚本按"相邻施法间隔 &gt; 4 秒"切出的停手窗口（含个人失误，不做共识过滤）。</summary>
    [JsonPropertyName("downtimeWindows")]
    public List<DowntimeWindow> DowntimeWindows { get; init; } = [];

    /// <summary>整场施法序列（按 `t` 升序）。</summary>
    [JsonPropertyName("casts")]
    public List<Cast> Casts { get; init; } = [];

    /// <summary>
    /// 一次施法。`guid` 是**游戏内动作 id**，与模拟器 `SimulatedActionSpec.ActionId` 同一个数
    /// （道具是七位以上的大数，如爆发药 34603667）；`name` 是报告客户端语言的显示名，
    /// 跨报告可能不同语言——**一切判定只认 guid，name 只给人看**。
    /// `target` 是 FFLogs actor id（null = 无目标事件，如自身为中心的团辅）。
    /// </summary>
    public sealed record Cast
    {
        [JsonPropertyName("t")]
        public long T { get; init; }

        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;

        [JsonPropertyName("guid")]
        public long Guid { get; init; }

        [JsonPropertyName("target")]
        public long? Target { get; init; }

        [JsonPropertyName("x")]
        public double X { get; init; }

        [JsonPropertyName("y")]
        public double Y { get; init; }
    }

    /// <summary>一个停手窗口：`from`/`to` 相对毫秒，`before`/`after` 是窗口两侧的显示名（人工核对用）。</summary>
    public sealed record DowntimeWindow
    {
        [JsonPropertyName("from")]
        public long From { get; init; }

        [JsonPropertyName("to")]
        public long To { get; init; }

        [JsonPropertyName("ms")]
        public long Ms { get; init; }

        [JsonPropertyName("before")]
        public string Before { get; init; } = string.Empty;

        [JsonPropertyName("after")]
        public string After { get; init; } = string.Empty;
    }

    /// <summary>一次死亡：`t` 相对毫秒。</summary>
    public sealed record Death
    {
        [JsonPropertyName("t")]
        public long T { get; init; }
    }
}
