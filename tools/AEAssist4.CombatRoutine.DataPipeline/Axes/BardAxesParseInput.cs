using System.Globalization;

namespace AEAssist4.CombatRoutine.DataPipeline.Axes;

/// <summary>
/// 一份参与共识的 parse：参考序列里的身份 + 选中的 v2 缓存 + 已解码的事件。
/// 分析器只读这个值，不碰文件系统；测试可以直接构造它。
/// `actors` 是整份报告的 actor 清单（缓存原样），轴不用；`data buffs` 用它确认队友身份。
/// </summary>
public sealed record BardAxesParseInput(
    string Set,
    int Rank,
    string ReportCode,
    int FightId,
    long StartTime,
    long DurationMs,
    int BardActorId,
    IReadOnlyList<long> BossActorIds,
    string BossActorSource,
    IReadOnlyList<BardAxesEvent> Events,
    string CacheRelativePath,
    double IdentityHitRate,
    IReadOnlyList<BardAxesActor>? Actors = null)
{
    /// <summary>稳定的 parse 身份：`reportCode/fightId`（不把缓存目录名当身份）。</summary>
    public string Id => ReportCode + "/f" + FightId.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// `actors.json` 的一行：v2 只给 id / 显示名 / 子类型。子类型是职业名（`Bard`、`Scholar`…）
/// 或 `NPC` / `Boss` / `Pet` / `LimitBreak` / `Unknown`；不猜 `Unknown` 的玩家身份。
/// </summary>
public sealed record BardAxesActor(long Id, string Name, string SubType);
