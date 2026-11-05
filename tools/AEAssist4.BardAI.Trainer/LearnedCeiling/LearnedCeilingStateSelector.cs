using AEAssist4.BardAI.Trainer.Learned;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0.5 天花板的结构性状态采样：在参考序列的 GCD 决策位上，按时刻类别各取至多 <see cref="StructuralCapPerType"/> 个（均匀取点），
/// 再加 <see cref="RandomFramesPerParse"/> 个随机决策位（由种子决定）。同一序列 + 同一种子逐位一致。
/// 类别优先级：窗起点 > 歌切换 > IJ 前 > DoT 施加 > 目标切换 > 随机；同一决策位只记第一个命中的类别。
/// </summary>
public static class LearnedCeilingStateSelector
{
    /// <summary>每个结构性类别、每份 parse 最多取的状态数（均匀取点）。</summary>
    public const int StructuralCapPerType = 2;

    /// <summary>每份 parse 的随机帧数。</summary>
    public const int RandomFramesPerParse = 2;

    // 随机帧的尝试上限：撞上已选位置时重抽，超过上限就放弃，避免死循环。
    private const int RandomAttemptLimit = 64;

    // Raging Strikes（爆发窗的起点）、Iron Jaws（DoT 刷新）与三首歌的动作 id（见 SimulatedActionSpec 的 BardDefaults）。
    private const long RagingStrikesId = 101;
    private const long IronJawsId = 3560;

    /// <summary>可作为决策位的行：映射过、kind 为 gcd、且世界里可执行。</summary>
    public static bool IsDecision(FflogsReferenceSequence.ActionRow row) =>
        row.Mapped && row.Kind == "gcd" && DirectWorldReplay.IsExecutable(row.Id);

    /// <summary>在排序后的参考序列上选出结构性状态（按决策位时刻升序）。无决策位时返回空。</summary>
    public static IReadOnlyList<LearnedCeilingState> Select(FflogsReferenceSequence parse, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var rows = PrefixReplay.SortedRows(parse);
        var decisions = new List<int>();
        for (var index = 0; index < rows.Count; index++)
        {
            if (IsDecision(rows[index]))
                decisions.Add(index);
        }

        if (decisions.Count == 0)
            return [];

        // 键 = 决策位在 decisions 中的位置（不是行下标）。
        var assigned = new Dictionary<int, LearnedCeilingMomentKind>();

        var windowStarts = new List<int>();
        var songChanges = new List<int>();
        var beforeIronJaws = new List<int>();
        for (var index = 0; index < rows.Count; index++)
        {
            var id = rows[index].Id;
            if (id == RagingStrikesId)
                AddIfFound(windowStarts, FirstDecisionAtOrAfter(decisions, index));
            if (IsSong(id))
                AddIfFound(songChanges, FirstDecisionAtOrAfter(decisions, index));
            if (id == IronJawsId)
                AddIfFound(beforeIronJaws, LastDecisionBefore(decisions, index));
        }

        var dotApplies = new List<int>();
        var targetChanges = new List<int>();
        for (var position = 0; position < decisions.Count; position++)
        {
            var row = rows[decisions[position]];
            if (DirectWorldReplay.AppliesDot((uint)row.Id))
                dotApplies.Add(position);
            if (position > 0 && row.Target != rows[decisions[position - 1]].Target)
                targetChanges.Add(position);
        }

        AssignStructural(assigned, LearnedCeilingMomentKind.WindowStart, windowStarts);
        AssignStructural(assigned, LearnedCeilingMomentKind.SongChange, songChanges);
        AssignStructural(assigned, LearnedCeilingMomentKind.BeforeIronJaws, beforeIronJaws);
        AssignStructural(assigned, LearnedCeilingMomentKind.DotApply, dotApplies);
        AssignStructural(assigned, LearnedCeilingMomentKind.TargetChange, targetChanges);

        // 随机帧：种子决定抽取顺序；撞上已有类别的位置就重抽。
        var random = new LearnedScenarioRandom(seed);
        var randomPicked = 0;
        for (var attempt = 0; attempt < RandomAttemptLimit && randomPicked < RandomFramesPerParse; attempt++)
        {
            var position = random.Next(decisions.Count);
            if (assigned.ContainsKey(position))
                continue;
            assigned[position] = LearnedCeilingMomentKind.Random;
            randomPicked++;
        }

        return assigned
            .OrderBy(pair => decisions[pair.Key])
            .Select(pair =>
            {
                var row = rows[decisions[pair.Key]];
                return new LearnedCeilingState(decisions[pair.Key], row.T, (uint)row.Id, pair.Value);
            })
            .ToList();
    }

    // 歌曲开始的三个动作：Mage's Ballad（114）、Army's Paeon（116）、Wanderer's Minuet（3559）。
    private static bool IsSong(long id) => id is 114 or 116 or 3559;

    // 对一个类别：去重后均匀取至多 StructuralCapPerType 个，且不覆盖更高优先级已经占的位置。
    private static void AssignStructural(
        Dictionary<int, LearnedCeilingMomentKind> assigned,
        LearnedCeilingMomentKind kind,
        IEnumerable<int> candidates)
    {
        var distinct = candidates.Distinct().OrderBy(position => position).ToList();
        foreach (var position in PickEven(distinct, StructuralCapPerType))
        {
            if (!assigned.ContainsKey(position))
                assigned[position] = kind;
        }
    }

    // 从已排序列表里均匀取 cap 个（首、末必取；cap=1 取中间）。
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

    private static void AddIfFound(List<int> list, int position)
    {
        if (position >= 0)
            list.Add(position);
    }

    // 第一个行下标 ≥ rowIndex 的决策位在 decisions 中的位置；没有则 −1。
    private static int FirstDecisionAtOrAfter(IReadOnlyList<int> decisions, int rowIndex)
    {
        for (var position = 0; position < decisions.Count; position++)
        {
            if (decisions[position] >= rowIndex)
                return position;
        }

        return -1;
    }

    // 最后一个行下标 < rowIndex 的决策位在 decisions 中的位置；没有则 −1。
    private static int LastDecisionBefore(IReadOnlyList<int> decisions, int rowIndex)
    {
        for (var position = decisions.Count - 1; position >= 0; position--)
        {
            if (decisions[position] < rowIndex)
                return position;
        }

        return -1;
    }
}
