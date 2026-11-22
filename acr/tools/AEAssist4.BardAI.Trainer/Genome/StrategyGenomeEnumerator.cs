using AEAssist4.BardAI.Trainer.Search;

namespace AEAssist4.BardAI.Trainer.Genome;

/// <summary>
/// 离散穷举：只对**可搜索的离散维**做笛卡尔积，连续维沿用基线点，每个组合产出一个 <see cref="SearchPoint"/>。
///
/// <para>
/// 顺序是确定的：维度按 <see cref="SearchKnobs.All"/> 的声明序，第一维最慢、最末一维最快
/// （与 odometer 一样）。所以「同装配、同数据、同 seed」的两次穷举逐点相同，截断也截在同一个位置。
/// </para>
/// <para>
/// 不另造评估通路：这里只造 <see cref="SearchPoint"/>，评估仍由调用方交给
/// <see cref="SearchPoint.Apply"/> + 现成的 episode 评估。
/// </para>
/// </summary>
internal static class StrategyGenomeEnumerator
{
    /// <summary>按上限做确定性穷举。</summary>
    /// <param name="space">有效搜索空间（含 space 覆盖）。</param>
    /// <param name="baseline">基线点：连续维与未被穷举的旋钮都取它的值。</param>
    /// <param name="maxPoints">点数上限；超过就按枚举序截断。</param>
    public static StrategyGenomeEnumeration Enumerate(
        StrategyGenomeSpace space,
        SearchPoint baseline,
        int maxPoints)
    {
        if (maxPoints < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPoints), maxPoints, "max points must be positive");
        }

        var discrete = space.Knobs.Where(k => space.ValuesOf(k).Count > 1).ToArray();
        // 钉死维（space 只给一个取值）不是搜索维，但它那一项是「唯一合法值」：基线点若不是那个值，
        // 每个点都要改过来，否则搜出来的组合不满足空间文件自己写的约束。
        var pinned = space.PinnedKnobs.ToDictionary(knob => knob, knob => space.ValuesOf(knob)[0]);
        var total = 1L;
        foreach (var knob in discrete)
        {
            total *= space.ValuesOf(knob).Count;
        }

        var points = new List<SearchPoint>();
        var index = new int[discrete.Length];
        while (points.Count < maxPoints)
        {
            var values = new Dictionary<SearchKnob, long>();
            foreach (var pair in baseline.Values)
            {
                values[pair.Key] = pair.Value;
            }

            for (var i = 0; i < discrete.Length; i++)
            {
                values[discrete[i]] = space.ValuesOf(discrete[i])[index[i]];
            }

            foreach (var pair in pinned)
            {
                values[pair.Key] = pair.Value;
            }

            points.Add(new SearchPoint(values));

            var digit = discrete.Length - 1;
            while (digit >= 0)
            {
                index[digit]++;
                if (index[digit] < space.ValuesOf(discrete[digit]).Count)
                {
                    break;
                }

                index[digit] = 0;
                digit--;
            }

            if (digit < 0)
            {
                break;
            }
        }

        return new StrategyGenomeEnumeration(total, maxPoints, discrete, points);
    }
}
