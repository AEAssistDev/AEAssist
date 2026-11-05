namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0.5 天花板的候选构造：在排序后的参考序列上，把某个 GCD 决策位替换成候选，返回整条新序列。
/// 不可用（无后继行、无第二 boss、非 DoT 施加行、时机无余量）时返回 null，调用方据此记"不可用"而不是记 0 增益。
/// 时刻只允许后移，且不越过下一行，所以排序稳定、其它行的时刻不变（延后一槽除外：它交换的是动作，时刻留在槽位上）。
/// </summary>
public static class LearnedCeilingVariants
{
    /// <summary>时机微调的最大后移量（毫秒）。</summary>
    public const long MaxTimingShiftMs = 500;

    /// <summary>
    /// 构造候选序列。<paramref name="rows"/> 必须是 <see cref="PrefixReplay.SortedRows"/> 的结果；
    /// <paramref name="rowIndex"/> 是决策位在该序列中的下标（参考候选忽略它，可传 −1）。
    /// </summary>
    public static FflogsReferenceSequence? Build(
        FflogsReferenceSequence parse,
        IReadOnlyList<FflogsReferenceSequence.ActionRow> rows,
        int rowIndex,
        LearnedCeilingCandidateKind kind)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(rows);
        if (kind == LearnedCeilingCandidateKind.Reference)
            return parse with { Actions = rows.ToList() };

        if (rowIndex < 0 || rowIndex >= rows.Count)
            throw new ArgumentOutOfRangeException(nameof(rowIndex), rowIndex, "decision index is outside the parse's rows");
        var current = rows[rowIndex];
        var edited = rows.ToList();

        switch (kind)
        {
            case LearnedCeilingCandidateKind.None:
                // NONE：删除这一行。世界到下一行的时刻才继续，槽位空过。
                edited.RemoveAt(rowIndex);
                return parse with { Actions = edited };

            case LearnedCeilingCandidateKind.Delay:
            {
                // 延后一槽：与下一行交换动作；时刻仍各自留在原来的槽位上（排序不变）。
                if (rowIndex + 1 >= rows.Count)
                    return null;
                var next = rows[rowIndex + 1];
                if (next.Id == current.Id)
                    return null;
                edited[rowIndex] = next with { T = current.T };
                edited[rowIndex + 1] = current with { T = next.T };
                return parse with { Actions = edited };
            }

            case LearnedCeilingCandidateKind.Target:
            {
                // 换目标：只对 DoT 施加行、且参考集确有第二 boss 时可用；boss ↔ boss2 互换。
                if (!DirectWorldReplay.AppliesDot((uint)current.Id) || !DirectWorldReplay.NeedsSecondTarget(parse))
                    return null;
                var flipped = current.Target switch
                {
                    "boss" => "boss2",
                    "boss2" => "boss",
                    _ => null,
                };
                if (flipped is null)
                    return null;
                edited[rowIndex] = current with { Target = flipped };
                return parse with { Actions = edited };
            }

            case LearnedCeilingCandidateKind.Timing:
            {
                // 时机微调：本行后移至多 MaxTimingShiftMs，且严格早于下一行（余量不足则不可用）。
                var nextT = rowIndex + 1 < rows.Count ? rows[rowIndex + 1].T : parse.DurationMs;
                var shift = Math.Min(MaxTimingShiftMs, nextT - current.T - 1);
                if (shift <= 0)
                    return null;
                edited[rowIndex] = current with { T = current.T + shift };
                return parse with { Actions = edited };
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown candidate kind");
        }
    }
}
