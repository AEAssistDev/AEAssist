using System.Globalization;

namespace AEAssist4.BardAI.Data.Axes;

/// <summary>
/// 一份参与共识的 parse：参考序列里的身份 + 选中的 v2 缓存 + 已解码的事件。
/// 分析器只读这个值，不碰文件系统；测试可以直接构造它。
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
    double IdentityHitRate)
{
    /// <summary>稳定的 parse 身份：`reportCode/fightId`（不把缓存目录名当身份）。</summary>
    public string Id => ReportCode + "/f" + FightId.ToString(CultureInfo.InvariantCulture);
}
