namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze apex-shadow` 的报告：表规模/构建耗时/命中率、影子差异点、采纳后的实测读数、判据结论。
/// `Baseline`/`Best`/`Delta` 都是重放量出来的前缀威力；`Offline*` 只是"逐点差额相加"的对照上界，不参与判定。
/// </summary>
internal sealed class ApexShadowReport
{
    public string Schema { get; init; } = "apex-shadow-v1";

    public required ApexShadowTableRow Table { get; init; }

    public required ApexShadowOptionsRow Options { get; init; }

    public required ApexShadowBaselineRow[] Baselines { get; init; }

    public required ApexShadowPointRow[] Points { get; init; }

    /// <summary>影子运行的差异点。</summary>
    public required ApexShadowDiffRow[] Diffs { get; init; }

    /// <summary>影子运行（只记不选，决策哈希必须与基线一致）。</summary>
    public required ApexShadowRunRow[] Shadow { get; init; }

    /// <summary>整场采纳表的选择。</summary>
    public required ApexShadowRunRow[] Adoption { get; init; }

    /// <summary>逐点提前采纳（只在该施放号上采纳，其余交回贪心）的整场读数。</summary>
    public required ApexShadowEarlyRow[] Early { get; init; }

    public required ApexShadowVerificationRow[] Verification { get; init; }

    public required ApexShadowVerdictRow Verdict { get; init; }

    public required string[] Notes { get; init; }
}

/// <summary>表规模与构建读数。</summary>
internal sealed class ApexShadowTableRow
{
    public required string FileSchema { get; init; }

    public required string File { get; init; }

    public required int Entries { get; init; }

    public required int DistinctKeys { get; init; }

    public required int DistinctCoarseKeys { get; init; }

    public required int Duplicates { get; init; }

    /// <summary>同键不同序列的键数（冲突）。</summary>
    public required int Conflicts { get; init; }

    public required string[] ConflictSamples { get; init; }

    public required string Hash { get; init; }

    /// <summary>构建墙钟秒数（并行）。</summary>
    public required double BuildSeconds { get; init; }

    public required int Replays { get; init; }

    public required ApexShadowSetCountRow[] PerSet { get; init; }

    public required ApexKeyDimension[] Dimensions { get; init; }
}

/// <summary>每集条目数。</summary>
internal sealed class ApexShadowSetCountRow
{
    public required string Set { get; init; }

    /// <summary>chosen 点数（域里有绝峰箭/爆裂箭且选中了它）。</summary>
    public required int Chosen { get; init; }

    public required int Entries { get; init; }

    public required int Failed { get; init; }

    /// <summary>落在前缀窗口之后、前缀差额结构性为 0 而跳过的点数。</summary>
    public required int Skipped { get; init; }
}

/// <summary>参数快照。</summary>
internal sealed class ApexShadowOptionsRow
{
    public required string[] Sets { get; init; }

    public required string Landscape { get; init; }

    /// <summary>前缀窗口（毫秒）。</summary>
    public required long PrefixMs { get; init; }

    /// <summary>整场推进余量（毫秒）。</summary>
    public required int AdvanceSlackMs { get; init; }

    public required int Threads { get; init; }

    public required int MaxReplays { get; init; }

    /// <summary>每集最多建几个点（0 = 全部 chosen）。</summary>
    public required int MaxPointsPerSet { get; init; }

    public required bool VerifyFullLength { get; init; }
}

/// <summary>一集的基线。</summary>
internal sealed class ApexShadowBaselineRow
{
    public required string Set { get; init; }

    public required string Landscape { get; init; }

    public required string? ScheduleFile { get; init; }

    public required string? ScheduleHash { get; init; }

    public required double Prefix { get; init; }

    public required double Whole { get; init; }

    public required string DecisionHash { get; init; }

    public required int Segments { get; init; }

    public required int Chosen { get; init; }

    public required int Missed { get; init; }

    /// <summary>相位表：Allowed 窗（原文）。</summary>
    public required string PhaseWindows { get; init; }

    public required bool PhaseDeclared { get; init; }

    /// <summary>相位与投影 <c>InBurstWindow</c> 对不上的记录数（核对时基，应为 0）。</summary>
    public required int PhaseMismatches { get; init; }
}

/// <summary>表里的一行（报告用）。</summary>
internal sealed class ApexShadowPointRow
{
    public required string Set { get; init; }

    public required int Cast { get; init; }

    /// <summary>段尾决策时刻。</summary>
    public required long AtMs { get; init; }

    public required string Key { get; init; }

    public required string CoarseKey { get; init; }

    public required int Domain { get; init; }

    public required double Baseline { get; init; }

    public required double Best { get; init; }

    public required double Delta { get; init; }

    public required int Leaves { get; init; }

    /// <summary>三格序列令牌。</summary>
    public required string Sequence { get; init; }

    /// <summary>三格施放时刻。</summary>
    public required long[] Slots { get; init; }

    /// <summary>是否与基线三连完全相同（没有任何改动空间）。</summary>
    public required bool MatchesBaseline { get; init; }
}

/// <summary>影子运行里的一个差异点。</summary>
internal sealed class ApexShadowDiffRow
{
    public required string Set { get; init; }

    public required int Cast { get; init; }

    public required long AtMs { get; init; }

    public required string Key { get; init; }

    /// <summary>命中的是表里哪一集的哪个施放号的条目。</summary>
    public required string EntrySet { get; init; }

    public required int EntryCast { get; init; }

    /// <summary>命中的是否就是本集本施放号的训练点。</summary>
    public required bool TrainedPoint { get; init; }

    /// <summary>生产策略的选择 / 表的第一格。</summary>
    public required string Inner { get; init; }

    public required string Table { get; init; }

    public required string Sequence { get; init; }

    /// <summary>表里这条的实测差额。</summary>
    public required double EntryDelta { get; init; }

    public required bool Differ { get; init; }

    /// <summary>这条差异在采纳模式里是否真的被钉住（影子模式恒为 false）。</summary>
    public required bool Forced { get; init; }

    /// <summary>这一串是否在第二格起被放弃。</summary>
    public required bool Abandoned { get; init; }
}

/// <summary>一次整场运行（基线 / 影子 / 采纳）的读数。</summary>
internal sealed class ApexShadowRunRow
{
    public required string Set { get; init; }

    /// <summary>模式：baseline / shadow / adopt。</summary>
    public required string Mode { get; init; }

    public required double Prefix { get; init; }

    /// <summary>整场威力（前缀之外的也算）。</summary>
    public required double Whole { get; init; }

    public required string DecisionHash { get; init; }

    /// <summary>GCD 决策段数。</summary>
    public required int Segments { get; init; }

    public required int Lookups { get; init; }

    public required int Hits { get; init; }

    /// <summary>命中但第一格不在当场域里的段数。</summary>
    public required int Stale { get; init; }

    /// <summary>真正开始强制的次数 / 第二格起放弃的次数。</summary>
    public required int Forced { get; init; }

    public required int Abandoned { get; init; }

    public required int Diffs { get; init; }

    /// <summary>相对基线的差额（威力 / %）。</summary>
    public required double Delta { get; init; }

    public required double DeltaPercent { get; init; }
}

/// <summary>逐点提前采纳的整场读数。</summary>
internal sealed class ApexShadowEarlyRow
{
    public required string Set { get; init; }

    public required int Cast { get; init; }

    public required string Sequence { get; init; }

    public required bool Differ { get; init; }

    /// <summary>表里这条的实测差额（截断尺子）。</summary>
    public required double TableDelta { get; init; }

    /// <summary>整场实得差额。</summary>
    public required double RealizedDelta { get; init; }

    public required double Prefix { get; init; }

    /// <summary>整场是否真的按表钉住了（段内三格都命中）。</summary>
    public required bool Applied { get; init; }
}

/// <summary>自检项。</summary>
internal sealed class ApexShadowVerificationRow
{
    public required string Name { get; init; }

    public required bool Ok { get; init; }

    public required string Detail { get; init; }
}

/// <summary>判定：数字 + 三档结论。</summary>
internal sealed class ApexShadowVerdictRow
{
    /// <summary>三集基线前缀之和 / 整场采纳后的前缀之和。</summary>
    public required double BaselinePrefix { get; init; }

    public required double AdoptedPrefix { get; init; }

    /// <summary>实得差额（威力 / %）。</summary>
    public required double RealizedDelta { get; init; }

    public required double RealizedPercent { get; init; }

    /// <summary>逐点差额相加的上界（chosen）。</summary>
    public required double OfflineDelta { get; init; }

    public required double OfflinePercent { get; init; }

    /// <summary>逐点提前采纳的差额之和（只在原轨迹上改一个点）。</summary>
    public required double EarlyDelta { get; init; }

    public required double EarlyPercent { get; init; }

    /// <summary>结论代码：none / candidate / integrate。</summary>
    public required string Verdict { get; init; }

    public required string Rationale { get; init; }
}
