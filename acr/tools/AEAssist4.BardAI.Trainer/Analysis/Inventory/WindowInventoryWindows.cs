using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>一个爆发窗的区间（闭开区间 <c>[StartMs, EndMs)</c>，战斗毫秒）。</summary>
internal readonly record struct InventoryWindowSpan(long StartMs, long EndMs)
{
    /// <summary>这个窗覆盖多长（毫秒）。</summary>
    public long LengthMs => EndMs - StartMs;
}

/// <summary>
/// 爆发窗的**客观**口径：不读战斗轴、不读 <c>PlannerState.BurstWindowKnown</c>，只用「三件团辅被施放出去了」这个事实推窗。
/// <para>
/// 口径：把每次猛者之击（101）、战斗之声（118）、光辉序曲（25785）的施放看成区间
/// <c>[施放时刻, 施放时刻 + 该状态的实际时长)</c>，取这些区间**并集的连通分量**，每个连通分量的外凸包就是一个窗
/// <c>[最早施放, 最晚到期)</c>。
/// </para>
/// <para>
/// 取并集不取交集：三件团辅不是同一拍落地的，交集会在猛者刚落地的那几秒里读成「没开窗」，而那几秒的资源正是窗头要看的。
/// 本口径只依赖施放序列（战斗记录里必然有），所以有轴、无轴、木桩、真机重放读出来是同一套窗。
/// </para>
/// <para>
/// 与状态轴差 300 毫秒：世界在施放后 300 毫秒（动画锁）才让状态落地，所以「状态在场区间」是本口径整体平移到落地拍的
/// 同一个区间，长度与成员完全一致；取施放时刻是因为窗头要回答「按下第一个团辅那一拍手里有多少」。
/// </para>
/// </summary>
internal static class WindowInventoryWindows
{
    /// <summary>三件团辅的施放动作 id：猛者之击、战斗之声、光辉序曲。</summary>
    public static IReadOnlyList<uint> PartyBuffGameIds { get; } = [101u, 118u, 25785u];

    /// <summary>
    /// 从施放序列推爆发窗。只认三件团辅；其余动作当噪声跳过。
    /// 结果按起点升序、互不相交（连通分量天然不重叠）。
    /// </summary>
    public static IReadOnlyList<InventoryWindowSpan> Derive(IReadOnlyList<(long AtMs, uint GameId)> casts)
    {
        List<InventoryWindowSpan> spans = [];
        for (var index = 0; index < casts.Count; index++)
        {
            var (atMs, gameId) = casts[index];
            if (!PartyBuffGameIds.Contains(gameId))
                continue;
            spans.Add(new InventoryWindowSpan(atMs, atMs + DurationOf(gameId)));
        }

        if (spans.Count == 0)
            return [];

        spans.Sort(static (left, right) =>
            left.StartMs != right.StartMs ? left.StartMs.CompareTo(right.StartMs) : left.EndMs.CompareTo(right.EndMs));

        List<InventoryWindowSpan> merged = [];
        var start = spans[0].StartMs;
        var end = spans[0].EndMs;
        for (var index = 1; index < spans.Count; index++)
        {
            var span = spans[index];
            // 相交或首尾相接就并进同一簇：窗与窗之间的间隔永远大于团辅时长，所以不会误并。
            if (span.StartMs <= end)
            {
                if (span.EndMs > end)
                    end = span.EndMs;
                continue;
            }

            merged.Add(new InventoryWindowSpan(start, end));
            start = span.StartMs;
            end = span.EndMs;
        }

        merged.Add(new InventoryWindowSpan(start, end));
        return merged;
    }

    /// <summary>某个团辅动作施放后状态在场多久（毫秒），读事实表的状态时长。</summary>
    public static long DurationOf(uint gameId) => gameId switch
    {
        101u => StatusDurationMs(BardStatusIds.RagingStrikes),
        118u => StatusDurationMs(BardStatusIds.BattleVoice),
        25785u => StatusDurationMs(BardStatusIds.RadiantFinale),
        _ => throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a party buff action id."),
    };

    // 状态时长读事实表（`GeneratedFacts.Statuses`），不在账里写第二份字面量。
    private static long StatusDurationMs(uint statusId)
    {
        foreach (var status in GeneratedFacts.Statuses)
        {
            if (status.Id == statusId)
                return status.DurationMs;
        }

        throw new ArgumentOutOfRangeException(
            nameof(statusId), statusId, "Status id is not published by the job facts table.");
    }
}
