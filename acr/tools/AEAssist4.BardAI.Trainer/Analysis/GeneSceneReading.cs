namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 配对验证里一场的读数：两臂的 objective，以及观测（`Observability`）里与本基因相关的五项读数
/// （`weaveDenied`；`noteSkipped` 的 `song`/`burst` 两列；`dotSnapshot` 的倍率直方图与 DoT 存活毫秒；
/// `ppStacks` 三层分布）。
///
/// <para>
/// 口径照抄 <see cref="EpisodeResult.ObservabilitySuffix"/>，不合并、不换名：
/// `dotSnapshot` 是**倍率直方图**（`1.00:37.1% 1.01:25.2% …`），不是存活毫秒；存活毫秒另起一列。
/// 合并列会让"DoT 快照倍率退化、但总算没掉"这种退化在报告里看不见。
/// </para>
/// </summary>
internal sealed record GeneSceneReading(
    string Scene,
    double Weight,
    double BaselineObjective,
    double GeneObjective,
    int Applied,
    int WeaveDeniedBaseline,
    int WeaveDeniedGene,
    int NoteSkippedSongBaseline,
    int NoteSkippedSongGene,
    int NoteSkippedBurstBaseline,
    int NoteSkippedBurstGene,
    long DotAliveBaseline,
    long DotAliveGene,
    IReadOnlyList<DotSnapshotBucket> DotBucketsBaseline,
    IReadOnlyList<DotSnapshotBucket> DotBucketsGene,
    int PpBaseline1,
    int PpBaseline2,
    int PpBaseline3,
    int PpGene1,
    int PpGene2,
    int PpGene3)
{
    /// <summary>objective 变化（绝对，威力口径）。</summary>
    public double Delta => GeneObjective - BaselineObjective;

    /// <summary>objective 变化（相对）。</summary>
    public double DeltaPercent => BaselineObjective > 0 ? Delta / BaselineObjective : double.NaN;

    /// <summary>这一场是否退化。</summary>
    public bool Regressed => Delta < 0;

    /// <summary>
    /// 两臂在这一场是否逐位相同：objective **与全部观测读数**都比。
    /// 只比 objective 会把"只改了 DoT 快照、没改威力"的基因错记成「无效」。
    /// </summary>
    public bool SameAsBaseline =>
        GeneObjective.Equals(BaselineObjective)
        && WeaveDeniedGene == WeaveDeniedBaseline
        && NoteSkippedSongGene == NoteSkippedSongBaseline
        && NoteSkippedBurstGene == NoteSkippedBurstBaseline
        && DotAliveGene == DotAliveBaseline
        && PpGene1 == PpBaseline1
        && PpGene2 == PpBaseline2
        && PpGene3 == PpBaseline3
        && SameBuckets(DotBucketsBaseline, DotBucketsGene);

    // 倍率直方图逐档比：倍率与毫秒都要相同（档序由观测层给，不重排）。
    private static bool SameBuckets(IReadOnlyList<DotSnapshotBucket> left, IReadOnlyList<DotSnapshotBucket> right)
    {
        if (ReferenceEquals(left, right))
            return true;
        if (left.Count != right.Count)
            return false;
        for (var index = 0; index < left.Count; index++)
        {
            if (!left[index].Multiplier.Equals(right[index].Multiplier) || left[index].Ms != right[index].Ms)
                return false;
        }

        return true;
    }
}
