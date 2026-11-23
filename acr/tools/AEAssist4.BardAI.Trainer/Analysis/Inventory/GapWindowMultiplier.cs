using AEAssist.ACR.BardAI.Bard;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个爆发窗内的**最高倍率**：三件团辅的状态在窗内同时在场的那一瞬，这一发该乘多少。
///
/// <para>
/// <b>为什么不是窗头那一瞬</b>：三件团辅不是同一拍落地的（起手是猛者先、战斗之声与光辉序曲后一拍，
/// 相差一个 GCD），窗头那一拍只有猛者已经生效。攒下来的充能是在窗**里**打出去的，
/// 它吃到的是"三件都挂上之后"的倍率，所以取窗内最大值才是那一发真实能拿到的倍率。
/// </para>
/// <para>
/// <b>只认职业事实</b>：状态 id 与其时长来自 <see cref="GeneratedFacts"/>（101 挂 125、118 挂 141、
/// 25785 挂 2964 与 3863），倍率来自 <see cref="BardDamageModifiers.MultiplierOf"/>，
/// 层数取 <c>StacksFromGauge == "coda-count"</c> 的那一层所用的尾声数（窗头账本行的 <c>arrived</c>）。
/// 表里没有倍率的状态（例如战斗之声 141）按 1 乘——世界侧的增伤表同样没有它，
/// 所以这个读数不把"战斗之声本身"算成增伤，只把它算成开窗条件。
/// </para>
/// <para>
/// <b>囊括不到的东西写在明面上</b>：队友侧支援窗（<c>SimulatedPartySpec</c> 的 ×1.15）、
/// 爆发药 ×1.10 都不在这里——前者不是本职业施放的状态、后者是道具且不在事实表里
/// （<see cref="BardDamageModifiers.Potion"/> 的注释已经写明这条差）。所以这个倍率是**下界**，
/// 折算出来的 <see cref="GapRow.GrossPotencyAtStake"/> 也是下界（可兑现那一列在它之下再按窗内格数截断）。
/// </para>
/// </summary>
internal static class GapWindowMultiplier
{
    /// <summary>
    /// 窗内最高倍率；窗内没有任何团辅施放（推不出窗，或整窗只有别人的 buff）时返回 null。
    /// </summary>
    public static float? Of(IReadOnlyList<(long AtMs, uint GameId)> casts, InventoryWindow window, int codaCount)
    {
        ArgumentNullException.ThrowIfNull(casts);
        ArgumentNullException.ThrowIfNull(window);

        List<(long Start, long End, uint StatusId, byte Stacks)> entries = [];
        for (var index = 0; index < casts.Count; index++)
        {
            var (atMs, gameId) = casts[index];
            if (atMs < window.StartMs || atMs >= window.EndMs)
                continue;
            if (!WindowInventoryWindows.PartyBuffGameIds.Contains(gameId))
                continue;

            foreach (var applied in AppliedStatusesOf(gameId))
            {
                entries.Add((
                    atMs,
                    atMs + applied.DurationMs,
                    applied.StatusId,
                    StacksOf(applied, codaCount)));
            }
        }

        if (entries.Count == 0)
            return null;

        // 候选时刻只取"状态集合会变化的那些点"：窗头与每一次施放。倍率在两次施放之间是常数。
        var best = 1f;
        var found = false;
        for (var index = -1; index < entries.Count; index++)
        {
            var instant = index < 0 ? window.StartMs : entries[index].Start;
            var product = 1f;
            for (var inner = 0; inner < entries.Count; inner++)
            {
                var entry = entries[inner];
                if (instant < entry.Start || instant >= entry.End)
                    continue;

                product *= BardDamageModifiers.MultiplierOf(entry.StatusId, entry.Stacks);
            }

            if (found && product <= best)
                continue;

            best = product;
            found = true;
        }

        return found ? best : null;
    }

    // 状态与其时长读事实表（含 `RadiantFinale` 的 3863 这类同一次施放挂的附加状态：倍率表里没有就是 1）。
    private static GeneratedFactAppliedStatus[] AppliedStatusesOf(uint gameId)
    {
        foreach (var action in GeneratedFacts.Actions)
        {
            if (action.Id == gameId)
                return action.AppliedStatuses;
        }

        throw new InvalidOperationException(
            $"GeneratedFacts has no action id {gameId}, so its applied statuses are unknown. "
            + "The window definition and the facts table must describe the same party buffs.");
    }

    // 层数：事实表说"从量谱读"的那一层用窗头的尾声数（光明神的最终乐章 1 + 2%×尾声数），其余用表里的定值。
    private static byte StacksOf(GeneratedFactAppliedStatus applied, int codaCount) =>
        string.Equals(applied.StacksFromGauge, "coda-count", StringComparison.Ordinal)
            ? (byte)Math.Clamp(codaCount, 0, byte.MaxValue)
            : (byte)Math.Clamp(applied.Stacks, 0, byte.MaxValue);
}
