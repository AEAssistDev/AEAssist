using AEAssist4.BardAI.Trainer.Learned;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// π₀ 标签规则（纯函数，不碰世界）。可执行行 = 映射过、kind 为 gcd/ogcd、且 <see cref="DirectWorldReplay.IsExecutable"/>。
/// GCD 锚点的 oGCD 标签 = 锚点之后 (t_g, t_g + N·SlotMs] 内第一条可执行 oGCD 的动作类；窗内无则 NONE。
/// </summary>
public static class Pi0Labels
{
    /// <summary>行是否可执行（与 <see cref="DirectWorldReplay"/> 的观察点同一判据）。</summary>
    public static bool IsExecutable(FflogsReferenceSequence.ActionRow row) =>
        row.Mapped && row.Kind is ("gcd" or "ogcd") && DirectWorldReplay.IsExecutable(row.Id);

    /// <summary>按时间稳定排序后的可执行行（与重放的遍历顺序一致）。</summary>
    public static List<FflogsReferenceSequence.ActionRow> Executable(IReadOnlyList<FflogsReferenceSequence.ActionRow> actions) =>
        actions.Where(IsExecutable).OrderBy(static row => row.T).ToList();

    /// <summary>GCD 锚点 <paramref name="gcdIndex"/>（指向 <paramref name="sorted"/>）的 oGCD 标签类下标。</summary>
    public static int OgcdLabelAt(IReadOnlyList<FflogsReferenceSequence.ActionRow> sorted, int gcdIndex, int labelN)
    {
        ArgumentNullException.ThrowIfNull(sorted);
        if (labelN <= 0)
            throw new ArgumentOutOfRangeException(nameof(labelN));
        var anchor = sorted[gcdIndex].T;
        var until = anchor + (long)labelN * Pi0Constants.SlotMs;
        for (var index = gcdIndex + 1; index < sorted.Count && sorted[index].T <= until; index++)
        {
            var row = sorted[index];
            if (row.Kind != "ogcd" || row.T <= anchor)
                continue;
            if (Pi0Candidates.TryActionOf(row.Id, out var action))
                return (int)action;
        }

        return Pi0Candidates.NoneIndex;
    }
}
