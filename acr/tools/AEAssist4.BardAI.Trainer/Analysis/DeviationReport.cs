namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze deviation` 的 JSON 报告（schema `m4-deviation-v3`：前缀威力改读
/// <see cref="Scenario.ScenarioRunner"/> 的 <c>PolicyWindowPotency</c>，与 `eval scenario --window` 同一个字段；
/// v2 的判定语义——三条规则同时满足才算需要精确解——不变）。
///
/// <para>
/// 必需的溯源字段全部在顶层：`sets` / `landscapeRequest` / `copies` / `profileHash` /
/// `totalReplays` / `elapsedSeconds` / `prefixMs`。`prefixMs` 是这次读数的口径——
/// 只统计 <c>[0, prefixMs)</c> 的伤害，重放本身跑副本原长。
/// </para>
/// </summary>
internal sealed record DeviationReport
{
    /// <summary>schema 版本。</summary>
    public string Schema { get; init; } = "m4-deviation-v3";

    /// <summary>生成时刻（本地时间，ISO 8601）。</summary>
    public string GeneratedAt { get; init; } = string.Empty;

    /// <summary>等价命令行。</summary>
    public string Command { get; init; } = string.Empty;

    /// <summary>研究口径是否显式放行。</summary>
    public bool AllowResearch { get; init; }

    /// <summary>逗号连接的集名（单值字段，便于快速筛查）。</summary>
    public string Set { get; init; } = string.Empty;

    /// <summary>本次测的集。</summary>
    public IReadOnlyList<string> Sets { get; init; } = [];

    /// <summary>命令行给的尺子参数。</summary>
    public string LandscapeRequest { get; init; } = string.Empty;

    /// <summary>每集实际用的尺子。</summary>
    public IReadOnlyList<LandscapeRow> Landscapes { get; init; } = [];

    /// <summary>每集副本数（固定 1）。</summary>
    public int Copies { get; init; } = 1;

    /// <summary>机制 profile id。</summary>
    public string ProfileId { get; init; } = string.Empty;

    /// <summary>机制 profile 的技能表哈希（与场景链路的 tableHash 同源）。</summary>
    public string ProfileHash { get; init; } = string.Empty;

    /// <summary>前缀口径的截止时刻（毫秒，从战斗开始算）；0 = 整场。</summary>
    public long PrefixMs { get; init; }

    /// <summary>前缀口径的文字定义。</summary>
    public string PrefixDefinition { get; init; } = string.Empty;

    /// <summary>效应量下限（百分比，历史命名 NoiseLine）：正 delta 超过它才算单点读数够大，不是判决线。</summary>
    public double NoiseLinePercent { get; init; } = 0.3;

    /// <summary>每类最多测多少个决策点。</summary>
    public int MaxPointsPerCategory { get; init; }

    /// <summary>每点最多偏离到几个候选。</summary>
    public int MaxCandidatesPerPoint { get; init; }

    /// <summary>强制重放预算。</summary>
    public int MaxReplays { get; init; }

    /// <summary>实际执行的强制重放次数。</summary>
    public int TotalReplays { get; init; }

    /// <summary>按预算截断后的计划强制重放次数（= <see cref="TotalReplays"/> 减去自检重放）。</summary>
    public int PlannedReplays { get; init; }

    /// <summary>整次测量（含基线、强制、自检）的墙钟秒数。</summary>
    public double ElapsedSeconds { get; init; }

    /// <summary>并行线程数。</summary>
    public int Threads { get; init; }

    /// <summary>基线行（每集一行）。</summary>
    public IReadOnlyList<BaselineRow> Baselines { get; init; } = [];

    /// <summary>跨集合并后的分类读数（判定表看这一张）。</summary>
    public IReadOnlyList<CategoryRow> OverallCategories { get; init; } = [];

    /// <summary>逐集分类读数（归因用）。</summary>
    public IReadOnlyList<CategoryRow> Categories { get; init; } = [];

    /// <summary>被测决策点与逐条偏离结果。</summary>
    public IReadOnlyList<PointRow> Points { get; init; } = [];

    /// <summary>自检：基线与重放的确定性证据。</summary>
    public VerificationRow Verification { get; init; } = new();

    /// <summary>口径与取舍说明。</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>一集用的尺子：轴名、轴文件与哈希、副本时长。</summary>
internal sealed record LandscapeRow
{
    /// <summary>集名。</summary>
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

    /// <summary>DoT 全局相位（毫秒）。</summary>
    public long DotPhaseMs { get; init; }
}

/// <summary>一集的基线读数，以及「录制包装不改行为」的证据。</summary>
internal sealed record BaselineRow
{
    /// <summary>集名。</summary>
    public string Set { get; init; } = string.Empty;

    /// <summary>榜名次。</summary>
    public int Rank { get; init; }

    /// <summary>副本时长（毫秒）。</summary>
    public long DurationMs { get; init; }

    /// <summary>基线整场总威力。</summary>
    public double PolicyPotency { get; init; }

    /// <summary>基线前缀威力。</summary>
    public double PrefixPotency { get; init; }

    /// <summary>参考侧整场总威力。</summary>
    public double ReferencePotency { get; init; }

    /// <summary>基线整场 R。</summary>
    public double Ratio { get; init; }

    /// <summary>基线决策哈希（十六进制）。</summary>
    public string DecisionHash { get; init; } = string.Empty;

    /// <summary>GCD 提交次数。</summary>
    public int GcdSubmissions { get; init; }

    /// <summary>oGCD 提交次数。</summary>
    public int OgcdSubmissions { get; init; }

    /// <summary>空决策次数。</summary>
    public int NoneChoices { get; init; }

    /// <summary>录制到的决策点数（含空域调用）。</summary>
    public int RecordedDecisions { get; init; }

    /// <summary>两遍基线是否逐位相同（决策哈希 + 整场威力）。</summary>
    public bool Deterministic { get; init; }

    /// <summary>录制包装是否与默认策略读出一模一样的轨迹。</summary>
    public bool WrapperMatchesDefault { get; init; }

    /// <summary>默认策略那一遍的决策哈希（对照）。</summary>
    public string DefaultDecisionHash { get; init; } = string.Empty;

    /// <summary>默认策略那一遍的整场威力（对照）。</summary>
    public double DefaultPolicyPotency { get; init; }

    /// <summary>失败原因（正常为 null）。</summary>
    public string? Error { get; init; }
}

/// <summary>一个决策类别的读数：被测点数、正 delta 数、最大/中位 delta，以及是否需要精确解。</summary>
internal sealed record CategoryRow
{
    /// <summary>集名；跨集合并行是 `all`。</summary>
    public string Set { get; init; } = "all";

    /// <summary>类别代号。</summary>
    public string Category { get; init; } = string.Empty;

    /// <summary>人读标签。</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>实际被测的决策点数。</summary>
    public int PointsTested { get; init; }

    /// <summary>被测的偏离条数。</summary>
    public int DeviationTests { get; init; }

    /// <summary>delta &gt; 0 的条数。</summary>
    public int PositiveDeltas { get; init; }

    /// <summary>delta 超过噪声线的条数。</summary>
    public int AboveNoise { get; init; }

    /// <summary>超噪声条数占该类偏离次数的百分比（规则①的分子/分母）。</summary>
    public double AboveNoisePercent { get; init; }

    /// <summary>逐集最大 delta；跨集行用来判「跨集同向」，逐集行只有自己一条。</summary>
    public IReadOnlyList<CategorySetMaxRow> SetMaxima { get; init; } = [];

    /// <summary>跨集同向：至少两集最大 delta 同号且都超噪声（规则②）。</summary>
    public bool CrossSetSameSign { get; init; }

    /// <summary>规则①：超噪声占比 ≥ 5%。</summary>
    public bool RuleAboveNoiseShare { get; init; }

    /// <summary>规则②：跨集同向。</summary>
    public bool RuleCrossSetSameSign { get; init; }

    /// <summary>规则③：被测决策点 ≥ 3。</summary>
    public bool RuleEnoughPoints { get; init; }

    /// <summary>该类实际执行的重放次数（含失败；不含基线、抽查与身份对照）。</summary>
    public int Replays { get; init; }

    /// <summary>该类重放的墙钟秒数之和（并行下逐类之和大于整次墙钟）。</summary>
    public double WallClockSeconds { get; init; }

    /// <summary>最大 delta（前缀威力）。</summary>
    public double MaxDelta { get; init; }

    /// <summary>最大 delta 的百分比。</summary>
    public double MaxDeltaPercent { get; init; }

    /// <summary>中位 delta。</summary>
    public double MedianDelta { get; init; }

    /// <summary>中位 delta 的百分比。</summary>
    public double MedianDeltaPercent { get; init; }

    /// <summary>平均 delta。</summary>
    public double MeanDelta { get; init; }

    /// <summary>最小 delta。</summary>
    public double MinDelta { get; init; }

    /// <summary>这一类是否需要精确解（规则①②③同时满足；逐集行不判跨集，恒为 false）。</summary>
    public bool NeedsSearch { get; init; }

    /// <summary>备注（例如「策略没有决策可偏离」）。</summary>
    public string? Note { get; init; }
}

/// <summary>某一集在某类别上的最大 delta，是规则②「跨集同向」的逐集证据。</summary>
internal sealed record CategorySetMaxRow
{
    /// <summary>集名。</summary>
    public string Set { get; init; } = string.Empty;

    /// <summary>该集该类的最大 delta（前缀威力）。</summary>
    public double MaxDelta { get; init; }

    /// <summary>该集该类的最大 delta 百分比。</summary>
    public double MaxDeltaPercent { get; init; }

    /// <summary>该集最大 delta 是否超过噪声线。</summary>
    public bool AboveNoise { get; init; }
}

/// <summary>一个被测决策点的明细。</summary>
internal sealed record PointRow
{
    /// <summary>集名。</summary>
    public string Set { get; init; } = string.Empty;

    /// <summary>榜名次。</summary>
    public int Rank { get; init; }

    /// <summary>类别代号。</summary>
    public string Category { get; init; } = string.Empty;

    /// <summary>车道（`gcd` / `ogcd`）。</summary>
    public string Lane { get; init; } = string.Empty;

    /// <summary>车道内决策序号（确定性命中键）。</summary>
    public int LaneIndex { get; init; }

    /// <summary>决策时刻（毫秒）。</summary>
    public long AtMs { get; init; }

    /// <summary>当时是否在爆发窗内。</summary>
    public bool InBurstWindow { get; init; }

    /// <summary>爆发窗标记是不是真实读数（false = 没报，按窗开着处理）。</summary>
    public bool BurstWindowKnown { get; init; }

    /// <summary>候选域大小。</summary>
    public int CandidateCount { get; init; }

    /// <summary>被选中的候选。</summary>
    public CandidateRow? Selected { get; init; }

    /// <summary>候选域全表。</summary>
    public IReadOnlyList<CandidateRow> Candidates { get; init; } = [];

    /// <summary>本点被测的偏离。</summary>
    public IReadOnlyList<DeviationRow> Deviations { get; init; } = [];
}

/// <summary>候选快照。</summary>
internal sealed record CandidateRow
{
    /// <summary>目录动作名（kebab-case）。</summary>
    public string Action { get; init; } = string.Empty;

    /// <summary>机制侧动作 id。</summary>
    public int ActionId { get; init; }

    /// <summary>目标形状。</summary>
    public string Target { get; init; } = string.Empty;

    /// <summary>即时收益。</summary>
    public float Gain { get; init; }

    /// <summary>群体覆盖数。</summary>
    public int Coverage { get; init; }

    /// <summary>是否是基线选中的那一个。</summary>
    public bool Selected { get; init; }
}

/// <summary>一条偏离的读数。</summary>
internal sealed record DeviationRow
{
    /// <summary>换成的目录动作名。</summary>
    public string Action { get; init; } = string.Empty;

    /// <summary>换成的动作 id。</summary>
    public int ActionId { get; init; }

    /// <summary>目标形状。</summary>
    public string Target { get; init; } = string.Empty;

    /// <summary>该候选的即时收益。</summary>
    public float Gain { get; init; }

    /// <summary>该候选与被选中项的即时收益差。</summary>
    public float GainDelta { get; init; }

    /// <summary>偏离后的前缀威力。</summary>
    public double DeviatedPrefixPotency { get; init; }

    /// <summary>偏离后的整场威力（只用于证明轨迹确实被改动）。</summary>
    public double DeviatedFullPotency { get; init; }

    /// <summary>前缀威力差。</summary>
    public double Delta { get; init; }

    /// <summary>前缀威力差百分比。</summary>
    public double DeltaPercent { get; init; }

    /// <summary>强制是否按完整身份命中。</summary>
    public bool ForceApplied { get; init; }

    /// <summary>强制是否只用同目录动作兜底。</summary>
    public bool ForceApproximated { get; init; }

    /// <summary>强制是否完全没命中。</summary>
    public bool ForceMissed { get; init; }

    /// <summary>该次重放的失败原因（正常为 null）。</summary>
    public string? Error { get; init; }
}

/// <summary>自检证据：基线确定性、包装等价性、偏离可复现性。</summary>
internal sealed record VerificationRow
{
    /// <summary>基线两遍是否逐位相同。</summary>
    public bool BaselineTwiceIdentical { get; init; }

    /// <summary>录制包装是否与默认策略等价。</summary>
    public bool WrapperMatchesDefault { get; init; }

    /// <summary>抽查的偏离重放条数。</summary>
    public int SpotChecks { get; init; }

    /// <summary>抽查是否全部可复现（同威力 + 同决策哈希）。</summary>
    public bool SpotChecksIdentical { get; init; }

    /// <summary>「强制回原选择」的对照重放条数。</summary>
    public int IdentityChecks { get; init; }

    /// <summary>「强制回原选择」是否逐位复现基线（delta = 0 且哈希相同）。</summary>
    public bool IdentityChecksExact { get; init; }

    /// <summary>「强制回原选择」的对照明细。</summary>
    public IReadOnlyList<SpotCheckRow> IdentityRows { get; init; } = [];

    /// <summary>强制偏离精确命中的条数。</summary>
    public int ForceExact { get; init; }

    /// <summary>强制偏离按目录兜底命中的条数。</summary>
    public int ForceApproximated { get; init; }

    /// <summary>强制偏离未命中的条数（命中判据偏了，delta 不可信）。</summary>
    public int ForceMissed { get; init; }

    /// <summary>抽查明细。</summary>
    public IReadOnlyList<SpotCheckRow> Rows { get; init; } = [];
}

/// <summary>一条偏离重放跑两遍的对照。</summary>
internal sealed record SpotCheckRow
{
    /// <summary>集名。</summary>
    public string Set { get; init; } = string.Empty;

    /// <summary>车道（`gcd` / `ogcd`）。</summary>
    public string Lane { get; init; } = string.Empty;

    /// <summary>车道内决策序号。</summary>
    public int LaneIndex { get; init; }

    /// <summary>决策时刻（毫秒）。</summary>
    public long AtMs { get; init; }

    /// <summary>换成的目录动作名。</summary>
    public string Action { get; init; } = string.Empty;

    /// <summary>第一遍前缀威力。</summary>
    public double FirstPotency { get; init; }

    /// <summary>第二遍前缀威力。</summary>
    public double SecondPotency { get; init; }

    /// <summary>第一遍决策哈希。</summary>
    public string FirstHash { get; init; } = string.Empty;

    /// <summary>第二遍决策哈希。</summary>
    public string SecondHash { get; init; } = string.Empty;

    /// <summary>两遍是否逐位相同。</summary>
    public bool Identical { get; init; }
}
