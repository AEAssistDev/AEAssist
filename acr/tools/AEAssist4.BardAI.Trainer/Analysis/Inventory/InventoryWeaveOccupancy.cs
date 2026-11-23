using AEAssist.ACR.BardAI.Policy;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个爆发窗里**实际已经发生的 oGCD 占用**：从施放序列按世界动作表的类别数出来，不写动作 id 名单。
///
/// <para>
/// 为什么必须单独扣：<see cref="InventoryWeaveCapacity.EstimateOf"/> 只扣了窗头排班强制交出的那几件，
/// 窗里还有别的 oGCD（九天连箭、侧风诱导箭、完美音调、歌、死亡箭雨……）在抢同一批格。不扣这一项，
/// 可兑现会把已经被别的动作占掉的格算成腾得出来。reference#1 的首窗就是例子：
/// 18 格网格 − 4 件排班 = 14，再 − 4 发碎心箭（本行）− 6 发其它 oGCD = 4 格。
/// </para>
/// <para>
/// 排班那几件**不再重复扣**：<see cref="InventoryWeaveCapacity.EstimateOf"/> 已经按排班表减过一次，
/// 这里把窗内排班动作 id 的施放排除在 <see cref="WindowOgcdUses.Unplanned"/> 之外，避免同一件扣两遍。
/// "排班内"只认 <see cref="SchedulePlan.Default"/>——这个诊断工具跑的就是出厂排班，没有自定义表。
/// </para>
/// <para>
/// 类别只认世界动作表（<see cref="BardActionTable.Actions"/>）：它按 id 给出 Gcd/Ogcd/Item/Potion，
/// 是"这一发生不生织入格"的唯一事实源。查不到的 id（药水、道具、别的职业）不算占用。
/// </para>
/// </summary>
internal static class InventoryWeaveOccupancy
{
    /// <summary>
    /// 窗内的 oGCD 占用：<see cref="Unplanned"/> = 排班之外的施放总数（<b>含</b>本资源自己的），
    /// <see cref="Own"/> = 其中属于本资源的那些。
    /// </summary>
    internal readonly record struct WindowOgcdUses(int Unplanned, int Own)
    {
        /// <summary>同窗里**别的**资源的 oGCD 占用：这是 <see cref="InventoryWeaveCapacity.EstimateOf"/> 没扣的那部分。</summary>
        public int Other => Unplanned - Own;
    }

    /// <summary>
    /// 数窗内（半开 <c>[startMs, endMs)</c>）的 oGCD 施放：排班之外的一共几发、其中本资源占几发。
    /// </summary>
    /// <param name="casts">整场施放（按时刻升序；账本原样给的那份）。</param>
    /// <param name="ownConsumerGameIds">本行的消费动作 id：它们在窗内的施放也算占用，只是从 "other" 里剔掉。</param>
    public static WindowOgcdUses Of(
        IReadOnlyList<(long AtMs, uint GameId)> casts,
        long startMs,
        long endMs,
        IReadOnlyList<uint> ownConsumerGameIds)
    {
        var unplanned = 0;
        var own = 0;
        for (var index = 0; index < casts.Count; index++)
        {
            var (atMs, gameId) = casts[index];
            if (atMs < startMs)
                continue;

            if (atMs >= endMs)
                break;

            if (!IsUnplannedOgcd(gameId))
                continue;

            unplanned++;
            if (ownConsumerGameIds.Contains(gameId))
                own++;
        }

        return new WindowOgcdUses(unplanned, own);
    }

    // 排班动作已经由 `InventoryWeaveCapacity.EstimateOf` 按件扣过，这里再数一次就是重复扣。
    private static bool IsUnplannedOgcd(uint gameId) =>
        !ScheduledActionIds.Contains(gameId)
        && KindByActionId.TryGetValue(gameId, out var kind)
        && kind == SimulatedActionKind.Ogcd;

    private static readonly HashSet<uint> ScheduledActionIds = BuildScheduledActionIds();

    private static readonly Dictionary<uint, SimulatedActionKind> KindByActionId = BuildKindByActionId();

    private static HashSet<uint> BuildScheduledActionIds()
    {
        HashSet<uint> ids = [];
        foreach (var step in SchedulePlan.Default.BurstHead)
            ids.Add(step.ActionId);

        return ids;
    }

    private static Dictionary<uint, SimulatedActionKind> BuildKindByActionId()
    {
        Dictionary<uint, SimulatedActionKind> map = [];
        foreach (var action in BardActionTable.Actions)
            map[action.ActionId] = action.Kind;

        return map;
    }
}
