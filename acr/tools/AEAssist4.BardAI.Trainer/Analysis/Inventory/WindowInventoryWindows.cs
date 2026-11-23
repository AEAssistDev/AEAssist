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
/// 爆发窗的**客观**口径：不读战斗轴、不读 <c>PlannerState.BurstWindowKnown</c>，
/// 只用"三件团辅被施放出去了"这个事实把窗推出来。
///
/// <para>
/// <b>口径（逐字）</b>：把每一次猛者之击（101）、战斗之声（118）、光辉序曲（25785）的施放看成区间
/// <c>[施放时刻, 施放时刻 + 该状态的实际时长)</c>，取这些区间<b>并集的连通分量</b>，
/// 每个连通分量的外凸包就是一个爆发窗 <c>[最早施放, 最晚到期)</c>。
/// </para>
/// <para>
/// <b>为什么是并集而不是交集</b>：三件团辅不是同一拍落地的（起手是猛者先、战斗之声与光辉序曲后一拍），
/// 所以"三件同时在场的交集"会比玩家实际吃到的增伤区间短——它在猛者刚落地的那几秒里读成"没开窗"，
/// 而那几秒的资源正是窗头要看的。并集连通分量覆盖"至少有一件团辅在生效"的整段，才是玩家心里的那个窗。
/// </para>
/// <para>
/// <b>为什么它在无轴时也成立</b>：这个定义只依赖"谁在什么时候按了哪个键"，也就是战斗记录里必然有的
/// 施放序列；战斗轴（<c>burstWindows</c>）只是"打算什么时候开"的声明，木桩与真机日志里往往没有
///（<c>timeline=&lt;none&gt;</c>），但施放序列一定有。所以有轴、无轴、木桩、真机重放读出来的是同一套窗。
/// </para>
/// <para>
/// <b>与状态轴的 300 毫秒错位</b>：世界在施放后 300 毫秒（动画锁）才让状态真正落地，状态再从落地起
/// 计满 20000 毫秒，所以"状态在场区间"是 <c>[施放+300, 最晚施放+300+20000)</c>；
/// 本口径给的是它整体平移 300 毫秒的同一个区间，<b>长度与成员完全一致</b>。取施放时刻而不是落地时刻的理由：
/// 窗头要回答的问题就是"按下第一个团辅那一拍手里有多少"，而那一拍就是施放拍。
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
