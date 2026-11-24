using AEAssist4.BardAI.Trainer.Search;

namespace AEAssist4.BardAI.Trainer.Genome;

/// <summary>
/// 离散穷举：只对可搜索的离散维做笛卡尔积，连续维沿用基线点，每个组合产出一个 <see cref="SearchPoint"/>。
/// 维度按 <see cref="SearchKnobs.All"/> 的声明序、第一维最慢，所以同输入两次穷举逐点相同，截断也截在同一处。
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
        // 钉死维（space 只给一个取值）不参与穷举，但每个点都要写成那个唯一合法值。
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
