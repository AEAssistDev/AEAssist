namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一次 `analyze gene-miner` 的全部读数：ledger 口径、门槛、模式终态表、候选与配对、诊断档、
/// 视野对照、包装器等价性对照、等机制的模式。
///
/// <para>
/// 报告只渲染这份记录，不再回头读 ledger 或世界——所以"报告里的每个数字都是这一次跑出来的"
/// 可以靠类型面保证，而不是靠约定。
/// </para>
/// </summary>
internal sealed record GeneMinerReport(
    string Set,
    int Rank,
    string Landscape,
    long DurationMs,
    int MinSupport,
    double MinMeanRegret,
    int TopPatterns,
    int MaxCandidates,
    IReadOnlyList<int> Horizons,
    int DiagnosticCandidates,
    int? PerturbSeed,
    int LedgerCount,
    int LedgerScored,
    int LedgerUnscored,
    int LedgerGcd,
    int LedgerOgcd,
    double LedgerTotalRegret,
    int LedgerNegatives,
    IReadOnlyList<GenePatternFate> Fates,
    IReadOnlyList<GeneCandidateReport> Candidates,
    IReadOnlyList<GeneCandidate> Mechanisms,
    IReadOnlyList<GeneCandidateReport> Diagnostics,
    IReadOnlyList<GeneHorizonRow> HorizonRows,
    GeneControlResult Control,
    int DroppedCandidates,
    string? AxisScene,
    IReadOnlyList<string> Scenes)
{
    /// <summary>聚出的模式总数。</summary>
    public int RawPatternCount => Fates.Count;

    /// <summary>过门且翻成候选（= 可执行）的模式数。</summary>
    public int PassingPatternCount => Count(GenePatternStatus.Passing);

    /// <summary>过门但没有机制可表达的模式数。</summary>
    public int NotExecutablePatternCount => Count(GenePatternStatus.NotExecutable);

    /// <summary>过门（可执行 + 过门但没机制）的模式数。</summary>
    public int GatedPatternCount => PassingPatternCount + NotExecutablePatternCount;

    /// <summary>贪心与重解选了同一动作的零差异模式数。</summary>
    public int NoDifferencePatternCount => Count(GenePatternStatus.NoDifference);

    /// <summary>可评条数为 0 的模式数。</summary>
    public int UnscoredPatternCount => Count(GenePatternStatus.Unscored);

    /// <summary>平均悔值没过门的模式数。</summary>
    public int MeanRejectedPatternCount => Count(GenePatternStatus.Mean);

    /// <summary>可评条数没过门的模式数（含可执行与等机制两种）。</summary>
    public int SupportRejectedPatternCount => Count(GenePatternStatus.Support);

    /// <summary>可执行、只是可评条数不够的模式（覆盖不足）。</summary>
    public IReadOnlyList<GenePattern> UnderCovered
    {
        get
        {
            var list = new List<GenePattern>();
            foreach (var fate in Fates)
            {
                if (fate.Status == GenePatternStatus.Support && fate.Executable)
                    list.Add(fate.Pattern);
            }

            return list;
        }
    }

    /// <summary>被接受的候选数。</summary>
    public int AcceptedCount => Candidates.Count(static report => report.Pair.Accepted);

    /// <summary>被否决的候选数。</summary>
    public int RejectedCount => Candidates.Count(static report => report.Pair.Judged && !report.Pair.Accepted);

    /// <summary>配对里没产生任何差异、判不了的候选数。</summary>
    public int InertCount => Candidates.Count(static report => report.Pair.Inert);

    /// <summary>诊断档里真的改过口的候选数。</summary>
    public int DiagnosticInjectedCount => Diagnostics.Count(static report => report.Pair.Applied > 0);

    /// <summary>诊断档里被判否决的候选数。</summary>
    public int DiagnosticRejectedCount =>
        Diagnostics.Count(static report => report.Pair.Judged && !report.Pair.Accepted);

    private int Count(GenePatternStatus status)
    {
        var count = 0;
        foreach (var fate in Fates)
        {
            if (fate.Status == status)
                count++;
        }

        return count;
    }
}
