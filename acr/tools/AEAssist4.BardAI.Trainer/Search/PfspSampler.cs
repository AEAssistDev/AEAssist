using System.Globalization;
using System.Text;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// PFSP（prioritized fictitious self-play）采样：从联赛里挑"最打不过的"几个成员当本轮对手。
///
/// <para>
/// 权重 `w_i ∝ (1 - winRate_i)^2`——候选对某个成员赢得越多，这个成员越不值得再打；
/// 反过来，还没赢过的成员会被反复端上来。没有历史时按均匀权重，所以第一轮等价于随机抽。
/// </para>
/// <para>
/// 随机源由 `tag + round` 派生（FNV-1a），**不读时钟**：同一批次重跑两次抽到同一组对手，
/// 否则"这一代涨了"就无法区分是策略变了还是对手换了。
/// </para>
/// </summary>
internal static class PfspSampler
{
    /// <summary>没有历史时的胜率先验（既不是必胜也不是必败）。</summary>
    public const double UnknownWinRate = 0.5d;

    /// <summary>权重指数；2 = 强烈偏向没赢过的成员。</summary>
    public const double PriorityExponent = 2d;

    /// <summary>由批次标签与轮次派生一个稳定种子。</summary>
    /// <param name="tag">批次标签。</param>
    /// <param name="round">轮次（从 1 起）。</param>
    public static int SeedFor(string tag, int round)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        ArgumentOutOfRangeException.ThrowIfNegative(round);

        // FNV-1a 32 位：短、稳定、不依赖 string.GetHashCode 的随机化。
        var hash = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes(tag + ":" + round.ToString(CultureInfo.InvariantCulture)))
        {
            hash ^= b;
            hash *= 16777619u;
        }

        return (int)(hash & 0x7FFFFFFFu);
    }

    /// <summary>按 PFSP 权重归一化后的概率（与 <paramref name="members"/> 同序）。</summary>
    /// <param name="members">联赛成员。</param>
    /// <param name="winRates">指纹 → 候选对它的胜率；缺项按 <see cref="UnknownWinRate"/>。</param>
    public static double[] Weights(
        IReadOnlyList<LeagueSnapshot> members,
        IReadOnlyDictionary<string, double> winRates)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(winRates);
        GuardMembers(members);

        var weights = new double[members.Count];
        var total = 0d;
        for (var i = 0; i < members.Count; i++)
        {
            var rate = winRates.TryGetValue(members[i].Fingerprint, out var known)
                ? Math.Clamp(known, 0d, 1d)
                : UnknownWinRate;
            var weight = Math.Pow(1d - rate, PriorityExponent);
            weights[i] = weight;
            total += weight;
        }

        // 全胜（权重全 0）时退回均匀：否则抽样会除以 0。
        if (total <= 0d)
        {
            Array.Fill(weights, 1d);
            total = weights.Length;
        }

        for (var i = 0; i < weights.Length; i++)
            weights[i] /= total;

        return weights;
    }

    /// <summary>无放回抽 <paramref name="count"/> 个对手；成员不足时返回全部（按指纹排序）。</summary>
    /// <param name="members">联赛成员。</param>
    /// <param name="winRates">指纹 → 胜率。</param>
    /// <param name="count">本轮要几个对手。</param>
    /// <param name="random">抽样源（调用方用 <see cref="SeedFor"/> 派生）。</param>
    public static IReadOnlyList<LeagueSnapshot> Pick(
        IReadOnlyList<LeagueSnapshot> members,
        IReadOnlyDictionary<string, double> winRates,
        int count,
        Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        GuardMembers(members);

        if (count == 0 || members.Count == 0)
            return [];

        if (members.Count <= count)
            return members.OrderBy(member => member.Fingerprint, StringComparer.Ordinal).ToList();

        var remaining = members.ToList();
        var weights = Weights(remaining, winRates).ToList();
        var picked = new List<LeagueSnapshot>(count);
        for (var i = 0; i < count; i++)
        {
            var index = DrawIndex(weights, random);
            picked.Add(remaining[index]);
            remaining.RemoveAt(index);
            weights.RemoveAt(index);
        }

        return picked;
    }

    /// <summary>按权重抽一个下标；权重全 0 时均匀。</summary>
    private static int DrawIndex(IReadOnlyList<double> weights, Random random)
    {
        var total = weights.Sum();
        if (total <= 0d)
            return random.Next(weights.Count);

        var target = random.NextDouble() * total;
        for (var i = 0; i < weights.Count; i++)
        {
            target -= weights[i];
            if (target <= 0d)
                return i;
        }

        return weights.Count - 1;
    }

    private static void GuardMembers(IReadOnlyList<LeagueSnapshot> members)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in members)
        {
            if (!seen.Add(member.Fingerprint))
            {
                throw new InvalidDataException(
                    $"league contains member '{member.Fingerprint}' twice; a candidate cannot play itself.");
            }
        }
    }
}
