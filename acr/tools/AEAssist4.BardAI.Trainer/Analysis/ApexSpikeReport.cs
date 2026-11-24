namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze apex` 的机读报告：三槽穷举在「apex/blast 决策点」上的读数、自检证据与汇总。
/// `Delta = 最优 − 当前`，`DeltaPercent` 相对该集的基线前缀威力（与 <see cref="DeviationOutcome"/> 同口径）。
/// </summary>
internal sealed record ApexSpikeReport
{
    /// <summary>schema 名：字段面变动时改这里，机读产物才能判新旧。</summary>
    public string Schema { get; init; } = "apex-spike-v1";

    /// <summary>生成时间（本地时区，ISO 8601）。</summary>
    public required string GeneratedAt { get; init; }

    public required string Command { get; init; }

    public required bool AllowResearch { get; init; }

    /// <summary>集名列表（逗号连接）。</summary>
    public required string Set { get; init; }

    public required IReadOnlyList<string> Sets { get; init; }

    /// <summary>尺子请求（`auto` / `free` / boss id）。</summary>
    public required string LandscapeRequest { get; init; }

    public required IReadOnlyList<LandscapeRow> Landscapes { get; init; }

    /// <summary>每集副本数（固定 1，与 `eval scenario --copies=1` 一致）。</summary>
    public required int Copies { get; init; }

    public required string ProfileId { get; init; }

    public required string ProfileHash { get; init; }

    /// <summary>前缀口径的截止时刻（毫秒）。</summary>
    public required long PrefixMs { get; init; }

    /// <summary>搜索重放的世界推进上限（毫秒）。</summary>
    public required long AdvanceLimitMs { get; init; }

    public required string PrefixDefinition { get; init; }

    /// <summary>效应量下限（百分点）；不是判决线。</summary>
    public required double NoiseLinePercent { get; init; }

    /// <summary>视界（连续 GCD 格数）。</summary>
    public required int Horizon { get; init; }

    public required int MaxChosenPointsPerSet { get; init; }

    public required int MaxMissedPointsPerSet { get; init; }

    public required int PlannedReplays { get; init; }

    public required int TotalReplays { get; init; }

    public required double ElapsedSeconds { get; init; }

    public required int Threads { get; init; }

    public required IReadOnlyList<ApexBaselineRow> Baselines { get; init; }

    /// <summary>逐点读数（按集、车道内序号排序）。</summary>
    public required IReadOnlyList<ApexPointRow> Points { get; init; }

    public required IReadOnlyList<ApexSetSummaryRow> Summary { get; init; }

    public required ApexVerificationRow Verification { get; init; }

    public required IReadOnlyList<string> Notes { get; init; }
}

/// <summary>一集的基线读数，以及「截断重放 == 整场重放的前缀」这条前提的证据。</summary>
internal sealed record ApexBaselineRow
{
    public required string Set { get; init; }

    public required int Rank { get; init; }

    public required long DurationMs { get; init; }

    public required double PolicyPotency { get; init; }

    /// <summary>前缀威力（`[0, PrefixMs)`）。</summary>
    public required double PrefixPotency { get; init; }

    public required double ReferencePrefixPotency { get; init; }

    public required string DecisionHash { get; init; }

    /// <summary>录制到的决策点数（GCD + oGCD）。</summary>
    public required int RecordedDecisions { get; init; }

    /// <summary>基线的 GCD 帧数（宿主每帧都问一次 GCD 车道）。</summary>
    public required int GcdFrames { get; init; }

    /// <summary>折叠成施放级之后的 GCD 点数。</summary>
    public required int GcdCasts { get; init; }

    /// <summary>截断前的点数（未受点数上限影响）。</summary>
    public required int ChosenPoints { get; init; }

    public required int MissedPoints { get; init; }

    /// <summary>截断重放与整场重放的前缀威力是否逐位相同。</summary>
    public required bool TruncatedMatchesFull { get; init; }

    public required double TruncatedPrefixPotency { get; init; }

    /// <summary>整场重放两遍是否逐位相同（决策哈希 + 威力 + 前缀）。</summary>
    public required bool Deterministic { get; init; }

    public required bool WrapperMatchesDefault { get; init; }
}

/// <summary>一个被测点的三槽穷举读数：当前前缀、最优前缀、差额、最优序列与基线序列在穷举里的名次。</summary>
internal sealed record ApexPointRow
{
    public required string Set { get; init; }

    public required int Rank { get; init; }

    /// <summary>点的种类：`chosen`（基线打了 apex/blast）或 `missed`（本可以打但没打）。</summary>
    public required string Kind { get; init; }

    /// <summary>施放序号（GCD 施放，从 0 起；这是报告里的「点」）。</summary>
    public required int LaneIndex { get; init; }

    /// <summary>该施放首帧在录制里的车道内序号（逐帧口径，仅供复现）。</summary>
    public required int FrameIndex { get; init; }

    public required long AtMs { get; init; }

    public required bool InBurstWindow { get; init; }

    public required int DomainCount { get; init; }

    public required ApexStepRow? Selected { get; init; }

    /// <summary>当前（基线）前缀威力——整场的，不是这个点的局部值。</summary>
    public required double CurrentPrefixPotency { get; init; }

    public required double BestPrefixPotency { get; init; }

    /// <summary>差额：最优 − 当前。</summary>
    public required double Delta { get; init; }

    /// <summary>差额相对该集基线前缀威力的百分比。</summary>
    public required double DeltaPercent { get; init; }

    /// <summary>基线自己那条序列在穷举里的名次（1 = 最优）；找不到为 0。</summary>
    public required int BaselineRank { get; init; }

    public required int LeafCount { get; init; }

    /// <summary>中途走不通的分支数（下一格不存在）。</summary>
    public required int DeadEnds { get; init; }

    /// <summary>三格没有真的隔开一个 GCD（中间那格没交出去）而被略过的序列数。</summary>
    public required int CompressedLeaves { get; init; }

    public required int Failures { get; init; }

    /// <summary>「强制回基线三连」是否逐位复现基线前缀。</summary>
    public required bool IdentityExact { get; init; }

    public required bool FullVerified { get; init; }

    public required double FullPrefixPotency { get; init; }

    public required double FullPolicyPotency { get; init; }

    /// <summary>本点穷举的墙钟秒数（含复核）。</summary>
    public required double ElapsedSeconds { get; init; }

    public required IReadOnlyList<ApexStepRow> BestSequence { get; init; }

    /// <summary>前 5 条序列（含最优），按前缀威力降序。</summary>
    public required IReadOnlyList<ApexLeafRow> Alternatives { get; init; }

    /// <summary>该点的附加说明（例如槽位时刻没有递增）。</summary>
    public string? Note { get; init; }
}

/// <summary>序列里的一格：动作、时刻、以及在基线域里的即时收益。</summary>
internal sealed record ApexStepRow
{
    public required int LaneIndex { get; init; }

    public required long AtMs { get; init; }

    /// <summary>目录动作名（kebab-case）。</summary>
    public required string Action { get; init; }

    public required int ActionId { get; init; }

    public required string Target { get; init; }

    /// <summary>即时收益（候选生成给的那一个）。</summary>
    public required double Gain { get; init; }

    public required bool IsApexOrBlast { get; init; }
}

/// <summary>一条被穷举到的序列及其前缀威力。</summary>
internal sealed record ApexLeafRow
{
    public required double PrefixPotency { get; init; }

    /// <summary>相对当前基线的差额。</summary>
    public required double Delta { get; init; }

    public required IReadOnlyList<ApexStepRow> Sequence { get; init; }
}

/// <summary>一集的汇总：搜了几个点、几条超噪声、总差多少。</summary>
internal sealed record ApexSetSummaryRow
{
    public required string Set { get; init; }

    /// <summary>该集基线前缀威力（判百分比的分母）。</summary>
    public required double BaselinePrefixPotency { get; init; }

    public required int Points { get; init; }

    public required int ChosenPoints { get; init; }

    public required int MissedPoints { get; init; }

    /// <summary>单点超噪声线的点数。</summary>
    public required int AboveNoise { get; init; }

    /// <summary>逐点差额之和（独立上界，不可同时兑现）。</summary>
    public required double SumDelta { get; init; }

    /// <summary>相对该集基线前缀威力的百分比。</summary>
    public required double SumDeltaPercent { get; init; }

    public required double MaxDelta { get; init; }

    public required double MaxDeltaPercent { get; init; }

    public required double MedianDeltaPercent { get; init; }

    public required int Leaves { get; init; }

    /// <summary>该集墙钟秒数（搜索 + 复核）。</summary>
    public required double ElapsedSeconds { get; init; }
}

/// <summary>自检证据：每一条都必须是「是」，否则读数不可用。</summary>
internal sealed record ApexVerificationRow
{
    /// <summary>基线两遍逐位相同（决策哈希 + 威力 + 前缀）。</summary>
    public required bool BaselineTwiceIdentical { get; init; }

    public required bool WrapperMatchesDefault { get; init; }

    /// <summary>所有集的截断重放都与整场重放的前缀逐位相同。</summary>
    public required bool TruncationExact { get; init; }

    /// <summary>「强制回基线三连」的检查数，及其中逐位复现基线前缀的条数。</summary>
    public required int IdentityChecks { get; init; }

    public required int IdentityExact { get; init; }

    /// <summary>整场复核的赢家数，及其中与前缀读数逐位相同的条数。</summary>
    public required int FullLengthChecks { get; init; }

    public required int FullLengthExact { get; init; }

    /// <summary>重复重放的抽查数，及其中两遍逐位相同的条数。</summary>
    public required int RepeatChecks { get; init; }

    public required int RepeatIdentical { get; init; }

    /// <summary>强制序列按完整身份精确命中的格数 / 只能按目录动作兜底的格数 / 都命不中的格数。</summary>
    public required int ForceExact { get; init; }

    public required int ForceApproximated { get; init; }

    public required int ForceMissed { get; init; }
}
