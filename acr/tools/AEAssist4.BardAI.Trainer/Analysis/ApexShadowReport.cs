namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze apex-shadow` 的报告：表规模/构建耗时/命中率、影子差异点、采纳后的实测读数、判据结论。
///
/// <para>
/// 报告里**只有实测数**：`Baseline`/`Best`/`Delta` 都是重放量出来的前缀威力，
/// `Offline*` 才是"逐点差额相加"的上界（它只用来对照，不参与判定）。
/// </para>
/// </summary>
internal sealed class ApexShadowReport
{
    /// <summary>格式标识。</summary>
    public string Schema { get; init; } = "apex-shadow-v1";

    /// <summary>表本身。</summary>
    public required ApexShadowTableRow Table { get; init; }

    /// <summary>跑这次用的参数。</summary>
    public required ApexShadowOptionsRow Options { get; init; }

    /// <summary>每集基线。</summary>
    public required ApexShadowBaselineRow[] Baselines { get; init; }

    /// <summary>表条目一览。</summary>
    public required ApexShadowPointRow[] Points { get; init; }

    /// <summary>影子运行的差异点。</summary>
    public required ApexShadowDiffRow[] Diffs { get; init; }

    /// <summary>影子运行（只记不选，决策哈希必须与基线一致）。</summary>
    public required ApexShadowRunRow[] Shadow { get; init; }

    /// <summary>整场采纳表的选择。</summary>
    public required ApexShadowRunRow[] Adoption { get; init; }

    /// <summary>逐点提前采纳（只在该施放号上采纳，其余交回贪心）的整场读数。</summary>
    public required ApexShadowEarlyRow[] Early { get; init; }

    /// <summary>自检项。</summary>
    public required ApexShadowVerificationRow[] Verification { get; init; }

    /// <summary>判定。</summary>
    public required ApexShadowVerdictRow Verdict { get; init; }

    /// <summary>口径与代差说明。</summary>
    public required string[] Notes { get; init; }
}

/// <summary>表规模与构建读数。</summary>
internal sealed class ApexShadowTableRow
{
    /// <summary>表文件格式。</summary>
    public required string FileSchema { get; init; }

    /// <summary>表文件路径。</summary>
    public required string File { get; init; }

    /// <summary>条目数。</summary>
    public required int Entries { get; init; }

    /// <summary>不同完整键数。</summary>
    public required int DistinctKeys { get; init; }

    /// <summary>不同粗键数。</summary>
    public required int DistinctCoarseKeys { get; init; }

    /// <summary>同键同序列的条目数。</summary>
    public required int Duplicates { get; init; }

    /// <summary>同键不同序列的键数（冲突）。</summary>
    public required int Conflicts { get; init; }

    /// <summary>冲突键的前几个（报告用）。</summary>
    public required string[] ConflictSamples { get; init; }

    /// <summary>规范行哈希。</summary>
    public required string Hash { get; init; }

    /// <summary>构建墙钟秒数（并行）。</summary>
    public required double BuildSeconds { get; init; }

    /// <summary>构建总重放次数。</summary>
    public required int Replays { get; init; }

    /// <summary>每集条目数。</summary>
    public required ApexShadowSetCountRow[] PerSet { get; init; }

    /// <summary>键的维度说明。</summary>
    public required ApexKeyDimension[] Dimensions { get; init; }
}

/// <summary>每集条目数。</summary>
internal sealed class ApexShadowSetCountRow
{
    /// <summary>集名。</summary>
    public required string Set { get; init; }

    /// <summary>chosen 点数（域里有绝峰箭/爆裂箭且选中了它）。</summary>
    public required int Chosen { get; init; }

    /// <summary>进表的条目数。</summary>
    public required int Entries { get; init; }

    /// <summary>建表失败的条目数。</summary>
    public required int Failed { get; init; }

    /// <summary>落在前缀窗口之后、前缀差额结构性为 0 而跳过的点数。</summary>
    public required int Skipped { get; init; }
}

/// <summary>参数快照。</summary>
internal sealed class ApexShadowOptionsRow
{
    /// <summary>集。</summary>
    public required string[] Sets { get; init; }

    /// <summary>轴。</summary>
    public required string Landscape { get; init; }

    /// <summary>前缀窗口（毫秒）。</summary>
    public required long PrefixMs { get; init; }

    /// <summary>整场推进余量（毫秒）。</summary>
    public required int AdvanceSlackMs { get; init; }

    /// <summary>线程数。</summary>
    public required int Threads { get; init; }

    /// <summary>单点重放上限。</summary>
    public required int MaxReplays { get; init; }

    /// <summary>每集最多建几个点（0 = 全部 chosen）。</summary>
    public required int MaxPointsPerSet { get; init; }

    /// <summary>是否做了整场复核。</summary>
    public required bool VerifyFullLength { get; init; }
}

/// <summary>一集的基线。</summary>
internal sealed class ApexShadowBaselineRow
{
    /// <summary>集名。</summary>
    public required string Set { get; init; }

    /// <summary>轴名。</summary>
    public required string Landscape { get; init; }

    /// <summary>轴文件。</summary>
    public required string? ScheduleFile { get; init; }

    /// <summary>轴文件哈希。</summary>
    public required string? ScheduleHash { get; init; }

    /// <summary>前缀威力。</summary>
    public required double Prefix { get; init; }

    /// <summary>整场威力。</summary>
    public required double Whole { get; init; }

    /// <summary>决策哈希。</summary>
    public required string DecisionHash { get; init; }

    /// <summary>GCD 施放段数。</summary>
    public required int Segments { get; init; }

    /// <summary>chosen 点数。</summary>
    public required int Chosen { get; init; }

    /// <summary>missed 点数。</summary>
    public required int Missed { get; init; }

    /// <summary>相位表：Allowed 窗（原文）。</summary>
    public required string PhaseWindows { get; init; }

    /// <summary>相位表是否声明。</summary>
    public required bool PhaseDeclared { get; init; }

    /// <summary>相位与投影 <c>InBurstWindow</c> 对不上的记录数（核对时基，应为 0）。</summary>
    public required int PhaseMismatches { get; init; }
}

/// <summary>表里的一行（报告用）。</summary>
internal sealed class ApexShadowPointRow
{
    /// <summary>集。</summary>
    public required string Set { get; init; }

    /// <summary>施放号。</summary>
    public required int Cast { get; init; }

    /// <summary>段尾决策时刻。</summary>
    public required long AtMs { get; init; }

    /// <summary>完整键。</summary>
    public required string Key { get; init; }

    /// <summary>粗键。</summary>
    public required string CoarseKey { get; init; }

    /// <summary>入口域大小。</summary>
    public required int Domain { get; init; }

    /// <summary>基线三连前缀。</summary>
    public required double Baseline { get; init; }

    /// <summary>最优三连前缀。</summary>
    public required double Best { get; init; }

    /// <summary>差额。</summary>
    public required double Delta { get; init; }

    /// <summary>叶子数。</summary>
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
    /// <summary>集。</summary>
    public required string Set { get; init; }

    /// <summary>施放号。</summary>
    public required int Cast { get; init; }

    /// <summary>决策时刻。</summary>
    public required long AtMs { get; init; }

    /// <summary>命中键。</summary>
    public required string Key { get; init; }

    /// <summary>命中的是表里哪一集的条目。</summary>
    public required string EntrySet { get; init; }

    /// <summary>命中的是表里哪个施放号。</summary>
    public required int EntryCast { get; init; }

    /// <summary>命中的是否就是本集本施放号的训练点。</summary>
    public required bool TrainedPoint { get; init; }

    /// <summary>生产策略的选择。</summary>
    public required string Inner { get; init; }

    /// <summary>表的第一格。</summary>
    public required string Table { get; init; }

    /// <summary>表的三连。</summary>
    public required string Sequence { get; init; }

    /// <summary>表里这条的实测差额。</summary>
    public required double EntryDelta { get; init; }

    /// <summary>是否不同。</summary>
    public required bool Differ { get; init; }

    /// <summary>这条差异在采纳模式里是否真的被钉住（影子模式恒为 false）。</summary>
    public required bool Forced { get; init; }

    /// <summary>这一串是否在第二格起被放弃。</summary>
    public required bool Abandoned { get; init; }
}

/// <summary>一次整场运行（基线 / 影子 / 采纳）的读数。</summary>
internal sealed class ApexShadowRunRow
{
    /// <summary>集。</summary>
    public required string Set { get; init; }

    /// <summary>模式：baseline / shadow / adopt。</summary>
    public required string Mode { get; init; }

    /// <summary>前缀威力。</summary>
    public required double Prefix { get; init; }

    /// <summary>整场威力（前缀之外的也算）。</summary>
    public required double Whole { get; init; }

    /// <summary>决策哈希。</summary>
    public required string DecisionHash { get; init; }

    /// <summary>GCD 决策段数。</summary>
    public required int Segments { get; init; }

    /// <summary>查表段数。</summary>
    public required int Lookups { get; init; }

    /// <summary>命中段数。</summary>
    public required int Hits { get; init; }

    /// <summary>命中但第一格不在当场域里的段数。</summary>
    public required int Stale { get; init; }

    /// <summary>真正开始强制的次数。</summary>
    public required int Forced { get; init; }

    /// <summary>第二格起放弃的次数。</summary>
    public required int Abandoned { get; init; }

    /// <summary>与基线的差异点数。</summary>
    public required int Diffs { get; init; }

    /// <summary>相对基线的差额（威力）。</summary>
    public required double Delta { get; init; }

    /// <summary>相对基线的差额（%）。</summary>
    public required double DeltaPercent { get; init; }
}

/// <summary>逐点提前采纳的整场读数。</summary>
internal sealed class ApexShadowEarlyRow
{
    /// <summary>集。</summary>
    public required string Set { get; init; }

    /// <summary>施放号。</summary>
    public required int Cast { get; init; }

    /// <summary>三连。</summary>
    public required string Sequence { get; init; }

    /// <summary>是否与贪心选择不同。</summary>
    public required bool Differ { get; init; }

    /// <summary>表里这条的实测差额（截断尺子）。</summary>
    public required double TableDelta { get; init; }

    /// <summary>整场实得差额。</summary>
    public required double RealizedDelta { get; init; }

    /// <summary>整场前缀。</summary>
    public required double Prefix { get; init; }

    /// <summary>整场是否真的按表钉住了（段内三格都命中）。</summary>
    public required bool Applied { get; init; }
}

/// <summary>自检项。</summary>
internal sealed class ApexShadowVerificationRow
{
    /// <summary>检查名。</summary>
    public required string Name { get; init; }

    /// <summary>是否通过。</summary>
    public required bool Ok { get; init; }

    /// <summary>细节。</summary>
    public required string Detail { get; init; }
}

/// <summary>判定：数字 + 三档结论。</summary>
internal sealed class ApexShadowVerdictRow
{
    /// <summary>三集基线前缀之和。</summary>
    public required double BaselinePrefix { get; init; }

    /// <summary>整场采纳后的前缀之和。</summary>
    public required double AdoptedPrefix { get; init; }

    /// <summary>实得差额。</summary>
    public required double RealizedDelta { get; init; }

    /// <summary>实得差额（%）。</summary>
    public required double RealizedPercent { get; init; }

    /// <summary>逐点差额相加的上界（chosen）。</summary>
    public required double OfflineDelta { get; init; }

    /// <summary>上界（%）。</summary>
    public required double OfflinePercent { get; init; }

    /// <summary>逐点提前采纳的差额之和（只在原轨迹上改一个点）。</summary>
    public required double EarlyDelta { get; init; }

    /// <summary>逐点提前采纳（%）。</summary>
    public required double EarlyPercent { get; init; }

    /// <summary>结论代码：none / candidate / integrate。</summary>
    public required string Verdict { get; init; }

    /// <summary>结论与理由。</summary>
    public required string Rationale { get; init; }
}
