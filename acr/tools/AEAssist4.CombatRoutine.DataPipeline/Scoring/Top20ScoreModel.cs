namespace AEAssist4.CombatRoutine.DataPipeline.Scoring;

/// <summary>置信区间的取法定性：单侧 95 % 下界与双侧 95 % 区间是两个不同的量，两个名字不许互换。</summary>
public static class Top20ScoreQuantiles
{
    /// <summary>单侧 95 % 下界用的是 5 % 分位（不是双侧区间的 2.5 %）。</summary>
    public const double OneSidedLowerPercent = 5d;

    /// <summary>双侧 95 % 区间只用来看精度（半宽），不参与判定。</summary>
    public const double TwoSidedLowerPercent = 2.5d;

    /// <summary>双侧上端。</summary>
    public const double TwoSidedUpperPercent = 97.5d;
}

/// <summary>一次计分运行的冻结设置。数值全部写进报告，判据永远用未取整的值。</summary>
public sealed record Top20ScoreSettings(
    int Repetitions = 10_000,
    double Level = 0.95,
    double DamageGate = 0.98,
    double ExceedThreshold = 1.00,
    int BootstrapSeed = 20261030,
    string? PrimarySuperiorityFight = null);

/// <summary>KPI 的判定方向：`atLeast` 越高越好（对齐率），`atMost` 越低越好（空闲、漏放）。</summary>
public static class Top20ScoreDirections
{
    /// <summary>越高越好：用差值的下界判。</summary>
    public const string AtLeast = "atLeast";

    /// <summary>越低越好：用差值的上界判。</summary>
    public const string AtMost = "atMost";
}

/// <summary>KPI 容差的两种口径：绝对量，或参考均值的比例（比例必须在同一份配对 bootstrap 样本上重算）。</summary>
public static class Top20ScoreToleranceKinds
{
    /// <summary>绝对容差（单位与 KPI 相同）。</summary>
    public const string Absolute = "absolute";

    /// <summary>参考均值的比例；重采样时用该样本自己的参考均值。</summary>
    public const string ReferenceRelative = "referenceRelative";
}

/// <summary>一条 KPI 的声明（来自 `--kpis` 文件，不在代码里编默认阈值）。</summary>
public sealed record Top20ScoreKpiDeclaration(
    string Id,
    string Direction,
    string ToleranceKind,
    double Tolerance);

/// <summary>
/// `--kpis` 文件：显式声明每条 KPI 的方向与容差。没给这份声明时报告里 KPI 段是
/// `UNTESTED`——缺声明就是缺证据，不能当成通过。
/// </summary>
public sealed record Top20ScoreKpiDeclarations(IReadOnlyList<Top20ScoreKpiDeclaration> Kpis);

/// <summary>一对 parse 的输入：人类观测侧一行 + AI 侧多 seed。</summary>
public sealed record Top20ScorePair(
    string ParseId,
    string ReportGroup,
    string Set,
    string Fight,
    string Split,
    long DurationMs,
    double Reference,
    IReadOnlyList<double> AiSeeds);

/// <summary>ratio of means 及其区间。</summary>
public sealed record Top20ScoreRatio(
    double Point,
    double LowerOneSided,
    double UpperTwoSided,
    double LowerTwoSided,
    int Clusters,
    int Parses)
{
    /// <summary>双侧 95 % 精度区间的半宽（只用于样本量/精度论证，不是判定界）。</summary>
    public double PrecisionHalfWidth => (UpperTwoSided - LowerTwoSided) / 2d;
}

/// <summary>一场战斗的 damage 读数：非劣与优效分别判。</summary>
public sealed record Top20ScoreFight(
    string Fight,
    Top20ScoreRatio Ratio,
    double SuperiorityPValue,
    double SuperiorityAdjustedPValue,
    bool SuperioritySignificant);

/// <summary>一条 KPI 的读数与判定。</summary>
public sealed record Top20ScoreKpi(
    string Id,
    string Direction,
    string ToleranceKind,
    double Tolerance,
    double PointDifference,
    double Bound,
    double ReferenceMean,
    bool Pass);

/// <summary>每份 parse 的逐条读数（保留身份，不只有排序后的数值）。</summary>
public sealed record Top20ScoreParseRow(
    string ParseId,
    string Report,
    string Set,
    string Fight,
    string Split,
    int Seeds,
    double Reference,
    double AiMean,
    double Ratio,
    double DurationNormalizedRatio);

/// <summary>seed / 精度阶梯：证明"加 seed 缩不小由报告太少撑起来的区间"。</summary>
public sealed record Top20ScorePrecisionRow(
    string Fight,
    int SeedCount,
    double R,
    double LowerOneSided,
    double HalfWidth);

/// <summary>一条排除：结构合法但缺另一侧 / 与清单不符的行，逐条记，不补 0。</summary>
public sealed record Top20ScoreExclusion(string ParseId, string Reason, string Detail);

/// <summary>计分门（必守 / 可选）。</summary>
public sealed record Top20ScoreGate(string Id, bool Required, string Status, string Detail);

/// <summary>输入边界说明：这份报告读了什么、没读什么。</summary>
public sealed record Top20ScoreBoundary(
    string NetworkAccess,
    string CredentialsRead,
    string Writes,
    string ModelWeightsRead,
    IReadOnlyList<string> ReadFiles);

/// <summary>主张等级：`near`（非劣，下界 ≥ 门槛）与 `exceed`（优效，下界严格 &gt; 1）。</summary>
public sealed record Top20ScoreClaims(
    string DamageGateClaim,
    string SuperiorityClaim,
    string Detail,
    bool SealedDomainAvailable);

/// <summary>`brd-top20-score-v1` 报告根。</summary>
public sealed record Top20ScoreReport(
    string Schema,
    int Version,
    string GeneratedOn,
    Top20ScoreSettingsLink Settings,
    Top20ScoreInputs Inputs,
    Top20ScoreRatio Damage,
    double DurationNormalized,
    IReadOnlyList<Top20ScoreFight> Fights,
    IReadOnlyList<Top20ScoreKpi> Kpis,
    IReadOnlyList<Top20ScoreParseRow> Parses,
    IReadOnlyList<Top20ScorePrecisionRow> Precision,
    Top20ScoreClaims Claims,
    IReadOnlyList<Top20ScoreGate> Gates,
    IReadOnlyList<Top20ScoreExclusion> Exclusions,
    Top20ScoreBoundary Boundary,
    string SettingsHash);

/// <summary>
/// 设置回执：判定用的数值与它们是否已冻结。
/// <para>
/// <see cref="PartyWeight"/> 必须在这里：主判据是 `D_personal + w_party · D_party_delta`，换权重等于换判据。
/// 回执里没有它，两次不同权重的运行会得到同一个 <c>settingsHash</c>，"同一份设置"就成了一句空话。
/// </para>
/// </summary>
public sealed record Top20ScoreSettingsLink(
    int Repetitions,
    double Level,
    double DamageGate,
    double ExceedThreshold,
    int BootstrapSeed,
    string? PrimarySuperiorityFight,
    double PartyWeight,
    bool ThresholdsFrozen);

/// <summary>输入回执：清单与结果的来源与规模。</summary>
public sealed record Top20ScoreInputs(
    string ManifestSchema,
    string ManifestDatasetHash,
    string ResultsFile,
    int ResultRows,
    int ParsesJoined,
    int Reports,
    int SealedParses,
    int TouchedParses);
