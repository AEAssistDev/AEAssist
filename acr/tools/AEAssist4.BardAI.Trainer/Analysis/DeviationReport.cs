namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze deviation` 的 JSON 报告（schema `m4-deviation-v3`）。前缀威力读 `Scenario.ScenarioRunner` 的
/// `PolicyWindowPotency`，与 `eval scenario --window` 同源；判定是三条规则同时满足才算需要精确解。
/// 溯源字段（`sets` / `landscapeRequest` / `copies` / `profileHash` / `totalReplays` / `elapsedSeconds` / `prefixMs`）全在顶层。
/// </summary>
internal sealed record DeviationReport
{
    public string Schema { get; init; } = "m4-deviation-v3";

    public string GeneratedAt { get; init; } = string.Empty;

    public string Command { get; init; } = string.Empty;

    public bool AllowResearch { get; init; }

    /// <summary>逗号连接的集名（单值字段，便于快速筛查）。</summary>
    public string Set { get; init; } = string.Empty;

    public IReadOnlyList<string> Sets { get; init; } = [];

    public string LandscapeRequest { get; init; } = string.Empty;

    public IReadOnlyList<LandscapeRow> Landscapes { get; init; } = [];

    public int Copies { get; init; } = 1;

    public string ProfileId { get; init; } = string.Empty;

    /// <summary>机制 profile 的技能表哈希（与场景链路的 tableHash 同源）。</summary>
    public string ProfileHash { get; init; } = string.Empty;

    /// <summary>前缀口径的截止时刻（毫秒，从战斗开始算）；0 = 整场。</summary>
    public long PrefixMs { get; init; }

    public string PrefixDefinition { get; init; } = string.Empty;

    /// <summary>效应量下限（百分比）：不是判决线。</summary>
    public double NoiseLinePercent { get; init; } = 0.3;

    public int MaxPointsPerCategory { get; init; }

    public int MaxCandidatesPerPoint { get; init; }

    public int MaxReplays { get; init; }

    public int TotalReplays { get; init; }

    /// <summary>按预算截断后的计划强制重放次数（= <see cref="TotalReplays"/> 减去自检重放）。</summary>
    public int PlannedReplays { get; init; }

    public double ElapsedSeconds { get; init; }

    public int Threads { get; init; }

    public IReadOnlyList<BaselineRow> Baselines { get; init; } = [];

    /// <summary>跨集合并后的分类读数（判定表看这一张）。</summary>
    public IReadOnlyList<CategoryRow> OverallCategories { get; init; } = [];

    public IReadOnlyList<CategoryRow> Categories { get; init; } = [];

    public IReadOnlyList<PointRow> Points { get; init; } = [];

    public VerificationRow Verification { get; init; } = new();

    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>一集用的尺子：轴名、轴文件与哈希、副本时长。</summary>
internal sealed record LandscapeRow
{
    public string Set { get; init; } = string.Empty;

    /// <summary>尺子名（`free` 或 boss id）。</summary>
    public string Landscape { get; init; } = string.Empty;

    /// <summary>轴文件（仓库内相对路径；`free` 时 null）。</summary>
    public string? ScheduleFile { get; init; }

    /// <summary>轴文件 SHA-256（`free` 时 null）。</summary>
    public string? ScheduleHash { get; init; }

    /// <summary>轴声明总长（毫秒；`free` 为 0）。</summary>
    public long ScheduleLengthMs { get; init; }

    /// <summary>本条副本时长（毫秒）。</summary>
    public long DurationMs { get; init; }

    public long DotPhaseMs { get; init; }
}

/// <summary>一集的基线读数，以及「录制包装不改行为」的证据。</summary>
internal sealed record BaselineRow
{
    public string Set { get; init; } = string.Empty;

    public int Rank { get; init; }

    public long DurationMs { get; init; }

    /// <summary>基线整场总威力。</summary>
    public double PolicyPotency { get; init; }

    /// <summary>基线前缀威力。</summary>
    public double PrefixPotency { get; init; }

    public double ReferencePotency { get; init; }

    /// <summary>基线整场 R。</summary>
    public double Ratio { get; init; }

    public string DecisionHash { get; init; } = string.Empty;

    public int GcdSubmissions { get; init; }

    public int OgcdSubmissions { get; init; }

    public int NoneChoices { get; init; }

    public int RecordedDecisions { get; init; }

    /// <summary>两遍基线是否逐位相同（决策哈希 + 整场威力）。</summary>
    public bool Deterministic { get; init; }

    /// <summary>录制包装是否与默认策略读出一模一样的轨迹。</summary>
    public bool WrapperMatchesDefault { get; init; }

    public string DefaultDecisionHash { get; init; } = string.Empty;

    public double DefaultPolicyPotency { get; init; }

    /// <summary>失败原因（正常为 null）。</summary>
    public string? Error { get; init; }
}

/// <summary>一个决策类别的读数：被测点数、正 delta 数、最大/中位 delta，以及是否需要精确解。</summary>
internal sealed record CategoryRow
{
    /// <summary>集名；跨集合并行是 `all`。</summary>
    public string Set { get; init; } = "all";

    public string Category { get; init; } = string.Empty;

    public string Label { get; init; } = string.Empty;

    public int PointsTested { get; init; }

    public int DeviationTests { get; init; }

    public int PositiveDeltas { get; init; }

    public int AboveNoise { get; init; }

    /// <summary>超噪声条数占该类偏离次数的百分比（规则①的分子/分母）。</summary>
    public double AboveNoisePercent { get; init; }

    /// <summary>逐集最大 delta；跨集行用来判「跨集同向」，逐集行只有自己一条。</summary>
    public IReadOnlyList<CategorySetMaxRow> SetMaxima { get; init; } = [];

    /// <summary>规则②：至少两集最大 delta 同号且都超噪声。</summary>
    public bool CrossSetSameSign { get; init; }

    public bool RuleAboveNoiseShare { get; init; }

    public bool RuleCrossSetSameSign { get; init; }

    public bool RuleEnoughPoints { get; init; }

    public int Replays { get; init; }

    /// <summary>该类重放的墙钟秒数之和（并行下逐类之和大于整次墙钟）。</summary>
    public double WallClockSeconds { get; init; }

    public double MaxDelta { get; init; }

    public double MaxDeltaPercent { get; init; }

    public double MedianDelta { get; init; }

    public double MedianDeltaPercent { get; init; }

    public double MeanDelta { get; init; }

    public double MinDelta { get; init; }

    /// <summary>这一类是否需要精确解（规则①②③同时满足；逐集行不判跨集，恒为 false）。</summary>
    public bool NeedsSearch { get; init; }

    /// <summary>备注（例如「策略没有决策可偏离」）。</summary>
    public string? Note { get; init; }
}

/// <summary>某一集在某类别上的最大 delta，是规则②「跨集同向」的逐集证据。</summary>
internal sealed record CategorySetMaxRow
{
    public string Set { get; init; } = string.Empty;

    public double MaxDelta { get; init; }

    public double MaxDeltaPercent { get; init; }

    public bool AboveNoise { get; init; }
}

/// <summary>一个被测决策点的明细。</summary>
internal sealed record PointRow
{
    public string Set { get; init; } = string.Empty;

    public int Rank { get; init; }

    public string Category { get; init; } = string.Empty;

    /// <summary>车道（`gcd` / `ogcd`）。</summary>
    public string Lane { get; init; } = string.Empty;

    /// <summary>车道内决策序号（确定性命中键）。</summary>
    public int LaneIndex { get; init; }

    /// <summary>决策时刻（毫秒）。</summary>
    public long AtMs { get; init; }

    public bool InBurstWindow { get; init; }

    /// <summary>爆发窗标记是不是真实读数（false = 没报，按窗开着处理）。</summary>
    public bool BurstWindowKnown { get; init; }

    public int CandidateCount { get; init; }

    public CandidateRow? Selected { get; init; }

    /// <summary>候选域全表。</summary>
    public IReadOnlyList<CandidateRow> Candidates { get; init; } = [];

    public IReadOnlyList<DeviationRow> Deviations { get; init; } = [];
}

/// <summary>候选快照。</summary>
internal sealed record CandidateRow
{
    /// <summary>目录动作名（kebab-case）。</summary>
    public string Action { get; init; } = string.Empty;

    /// <summary>机制侧动作 id。</summary>
    public int ActionId { get; init; }

    public string Target { get; init; } = string.Empty;

    public float Gain { get; init; }

    public int Coverage { get; init; }

    /// <summary>是否是基线选中的那一个。</summary>
    public bool Selected { get; init; }
}

/// <summary>一条偏离的读数。</summary>
internal sealed record DeviationRow
{
    /// <summary>换成的目录动作名。</summary>
    public string Action { get; init; } = string.Empty;

    public int ActionId { get; init; }

    public string Target { get; init; } = string.Empty;

    public float Gain { get; init; }

    /// <summary>该候选与被选中项的即时收益差。</summary>
    public float GainDelta { get; init; }

    public double DeviatedPrefixPotency { get; init; }

    /// <summary>偏离后的整场威力（只用于证明轨迹确实被改动）。</summary>
    public double DeviatedFullPotency { get; init; }

    public double Delta { get; init; }

    public double DeltaPercent { get; init; }

    /// <summary>强制是否按完整身份命中。</summary>
    public bool ForceApplied { get; init; }

    /// <summary>强制是否只用同目录动作兜底。</summary>
    public bool ForceApproximated { get; init; }

    /// <summary>强制是否完全没命中（delta 不可信）。</summary>
    public bool ForceMissed { get; init; }

    /// <summary>该次重放的失败原因（正常为 null）。</summary>
    public string? Error { get; init; }
}

/// <summary>自检证据：基线确定性、包装等价性、偏离可复现性。</summary>
internal sealed record VerificationRow
{
    public bool BaselineTwiceIdentical { get; init; }

    public bool WrapperMatchesDefault { get; init; }

    public int SpotChecks { get; init; }

    /// <summary>抽查是否全部可复现（同威力 + 同决策哈希）。</summary>
    public bool SpotChecksIdentical { get; init; }

    public int IdentityChecks { get; init; }

    /// <summary>「强制回原选择」是否逐位复现基线（delta = 0 且哈希相同）。</summary>
    public bool IdentityChecksExact { get; init; }

    public IReadOnlyList<SpotCheckRow> IdentityRows { get; init; } = [];

    public int ForceExact { get; init; }

    public int ForceApproximated { get; init; }

    /// <summary>强制偏离未命中的条数（命中判据偏了，delta 不可信）。</summary>
    public int ForceMissed { get; init; }

    public IReadOnlyList<SpotCheckRow> Rows { get; init; } = [];
}

/// <summary>一条偏离重放跑两遍的对照。</summary>
internal sealed record SpotCheckRow
{
    public string Set { get; init; } = string.Empty;

    public string Lane { get; init; } = string.Empty;

    public int LaneIndex { get; init; }

    public long AtMs { get; init; }

    public string Action { get; init; } = string.Empty;

    public double FirstPotency { get; init; }

    public double SecondPotency { get; init; }

    public string FirstHash { get; init; } = string.Empty;

    public string SecondHash { get; init; } = string.Empty;

    public bool Identical { get; init; }
}
