using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 切点采样（计划 §5 第 2 步）：结构性时刻按优先级占名额（窗起点 &gt; 歌结束 &gt; DoT 过阈 &gt; 目标变化），
/// 名额不足时用固定种子对剩余 GCD 决策位做 Fisher–Yates 打乱后补入随机帧；结构性时刻超过上限时均匀取点。
/// 同一序列 + 同一种子逐位一致。
/// </summary>
public static class LearnedLabelCutSampler
{
    // Raging Strikes（窗起点）。
    private const long RagingStrikesId = 101;

    // 三首歌的开始动作：Mage's Ballad（114）、Army's Paeon（116）、Wanderer's Minuet（3559）。
    private static readonly long[] SongStartIds = [114, 116, 3559];

    /// <summary>在 parse 上选出至多 <paramref name="cap"/> 个切点（按时刻升序）。</summary>
    public static IReadOnlyList<LearnedLabelCut> Select(FflogsReferenceSequence parse, int cap, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cap);

        var rows = PrefixReplay.SortedRows(parse);
        var decisions = new List<int>();
        for (var index = 0; index < rows.Count; index++)
        {
            if (LearnedCeilingStateSelector.IsDecision(rows[index]))
                decisions.Add(index);
        }

        if (decisions.Count == 0)
            return [];

        // 键 = 决策位在 decisions 中的位置；先登记的结构性时刻优先。
        var assigned = new SortedDictionary<int, LearnedLabelMoment>();
        Assign(assigned, LearnedLabelMoment.WindowStart, WindowStartPositions(rows, decisions));
        Assign(assigned, LearnedLabelMoment.SongEnd, SongEndPositions(rows, decisions));
        Assign(assigned, LearnedLabelMoment.DotThreshold, DotPositions(rows, decisions));
        Assign(assigned, LearnedLabelMoment.TargetChange, TargetChangePositions(rows, decisions));

        if (assigned.Count > cap)
        {
            // 结构性时刻本身超过上限：在它们之中均匀取 cap 个。
            var kept = PickEven(assigned.Keys.ToList(), cap);
            var trimmed = new SortedDictionary<int, LearnedLabelMoment>();
            foreach (var position in kept)
                trimmed[position] = assigned[position];
            assigned = trimmed;
        }
        else
        {
            // 名额不足：固定种子打乱未占用位置，取前 (cap − 已占) 个作为随机帧。
            var random = new LearnedScenarioRandom(seed);
            var free = Enumerable.Range(0, decisions.Count).Where(position => !assigned.ContainsKey(position)).ToArray();
            for (var index = free.Length - 1; index > 0; index--)
            {
                var swap = random.Next(index + 1);
                (free[index], free[swap]) = (free[swap], free[index]);
            }

            var need = Math.Min(cap - assigned.Count, free.Length);
            for (var slot = 0; slot < need; slot++)
                assigned[free[slot]] = LearnedLabelMoment.Random;
        }

        return assigned
            .Select(pair =>
            {
                var row = rows[decisions[pair.Key]];
                return new LearnedLabelCut(decisions[pair.Key], row.T, row.Id, pair.Value);
            })
            .ToList();
    }

    // 窗起点：每个 Raging Strikes 行之后的第一个决策位。
    private static List<int> WindowStartPositions(IReadOnlyList<FflogsReferenceSequence.ActionRow> rows, List<int> decisions)
    {
        var positions = new List<int>();
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].Id != RagingStrikesId)
                continue;
            var position = decisions.FindIndex(decision => decision >= index);
            if (position >= 0)
                positions.Add(position);
        }

        return positions;
    }

    // 歌结束：每首歌开始后 45 秒之后的第一个决策位（歌时长 = BardGaugeFacts.SongDurationMs）。
    private static List<int> SongEndPositions(IReadOnlyList<FflogsReferenceSequence.ActionRow> rows, List<int> decisions)
    {
        var positions = new List<int>();
        for (var index = 0; index < rows.Count; index++)
        {
            if (!SongStartIds.Contains(rows[index].Id))
                continue;
            var endMs = rows[index].T + BardGaugeFacts.SongDurationMs;
            var position = decisions.FindIndex(decision => rows[decision].T >= endMs);
            if (position >= 0)
                positions.Add(position);
        }

        return positions;
    }

    // DoT 过阈：施加/刷新 DoT 的决策位（剩余跨过刷新阈值的时刻即施加时刻）。
    private static List<int> DotPositions(IReadOnlyList<FflogsReferenceSequence.ActionRow> rows, List<int> decisions)
    {
        var positions = new List<int>();
        for (var position = 0; position < decisions.Count; position++)
        {
            if (DirectWorldReplay.AppliesDot((uint)rows[decisions[position]].Id))
                positions.Add(position);
        }

        return positions;
    }

    // 目标变化：本决策位的目标与上一个决策位不同。
    private static List<int> TargetChangePositions(IReadOnlyList<FflogsReferenceSequence.ActionRow> rows, List<int> decisions)
    {
        var positions = new List<int>();
        for (var position = 1; position < decisions.Count; position++)
        {
            if (rows[decisions[position]].Target != rows[decisions[position - 1]].Target)
                positions.Add(position);
        }

        return positions;
    }

    // 先到先得登记：已占位置不覆盖。
    private static void Assign(SortedDictionary<int, LearnedLabelMoment> assigned, LearnedLabelMoment moment, IEnumerable<int> positions)
    {
        foreach (var position in positions.Distinct().OrderBy(value => value))
        {
            if (!assigned.ContainsKey(position))
                assigned[position] = moment;
        }
    }

    // 从已升序列表里均匀取 cap 个（首、末必取；cap = 1 取中间）。
    private static IReadOnlyList<int> PickEven(IReadOnlyList<int> sorted, int cap)
    {
        if (sorted.Count <= cap)
            return sorted;
        if (cap == 1)
            return [sorted[sorted.Count / 2]];

        var picks = new List<int>(cap);
        for (var slot = 0; slot < cap; slot++)
            picks.Add(sorted[(int)((long)slot * (sorted.Count - 1) / (cap - 1))]);
        return picks.Distinct().ToList();
    }
}
