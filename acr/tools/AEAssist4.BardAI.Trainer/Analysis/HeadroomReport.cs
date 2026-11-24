namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze headroom` 的报告（schema `headroom-v1`）：一类的「逐点上界 → 单点采纳 → 同时采纳整场」三档读数。
/// 三档定义与 <see cref="ApexShadowReport"/> 逐字一致：<c>Offline</c> 逐点相加（兑现不了）、
/// <c>Early</c> 原轨迹只改一个点、<c>Realized</c> 整场采纳后重跑的前缀威力；判据只看 <c>Realized</c>。
/// </summary>
internal sealed class HeadroomReport
{
    /// <summary>报告 schema 版本。</summary>
    public string Schema { get; set; } = "headroom-v1";

    /// <summary>生成时刻（本地时间，仅供人读；不进任何哈希）。</summary>
    public string GeneratedAt { get; set; } = "";

    public string Command { get; set; } = "";

    public string Category { get; set; } = "";

    public string CategoryLabel { get; set; } = "";

    public string[] Sets { get; set; } = [];

    public string Landscape { get; set; } = "";

    public long PrefixMs { get; set; }

    public int AdvanceSlackMs { get; set; }

    public int Threads { get; set; }

    public int MaxReplays { get; set; }

    public int Slots { get; set; }

    public bool VerifyFullLength { get; set; }

    public double NoiseLinePercent { get; set; }

    public double BaselinePrefix { get; set; }

    public HeadroomCriteriaRow Criteria { get; set; } = new();

    public HeadroomBaselineRow[] Baselines { get; set; } = [];

    public HeadroomCensusRow[] Census { get; set; } = [];

    public HeadroomCensusPointRow[] CensusPoints { get; set; } = [];

    public HeadroomTableRow Table { get; set; } = new();

    public HeadroomPointRow[] Points { get; set; } = [];

    public HeadroomAdoptRow[] Shadow { get; set; } = [];

    public HeadroomAdoptRow[] Adopt { get; set; } = [];

    public HeadroomAdoptRow[] Oracle { get; set; } = [];

    public HeadroomEarlyRow[] Early { get; set; } = [];

    public HeadroomVerdictRow Verdict { get; set; } = new();

    public HeadroomVerificationRow[] Verification { get; set; } = [];

    public string[] Notes { get; set; } = [];
}

/// <summary>跑之前写下的判据：分档正文与两个阈值（百分点；不是全仓判决线，判决看逐副本配对 Δ + 符号检验）。</summary>
internal sealed class HeadroomCriteriaRow
{
    public string Text { get; set; } =
        "可兑现收益（整场同时采纳后重跑的前缀差 / 三集基线前缀之和）：≥1.0% 判继续；"
        + "0.3%~1.0% 判低优先级；<0.3% 判关闭。三档只是本报告对效应量的分档，不是接受/拒绝线；逐点上界与单点采纳只作对照，不作判据。";

    public double IntegratePercent { get; set; } = 1.0;

    public double NoisePercent { get; set; } = 0.3;
}

/// <summary>逐集基线读数。</summary>
internal sealed class HeadroomBaselineRow
{
    public string Set { get; set; } = "";

    public string Landscape { get; set; } = "";

    public string? ScheduleFile { get; set; }

    public string? ScheduleHash { get; set; }

    public double Prefix { get; set; }

    public double Whole { get; set; }

    public string DecisionHash { get; set; } = "";

    public int Segments { get; set; }

    public int CategoryPoints { get; set; }

    public string PhaseWindows { get; set; } = "";

    public bool PhaseDeclared { get; set; }

    /// <summary>「由轴文件派生」与「宿主投影」两侧不符的次数。</summary>
    public int PhaseMismatches { get; set; }
}

/// <summary>一集的普查读数：窗口内该类点有多少、其中多少个有正替代、多少个超噪声。</summary>
internal sealed class HeadroomCensusRow
{
    public string Set { get; set; } = "";

    public int Points { get; set; }

    public int Positive { get; set; }

    /// <summary>超噪声点数（<see cref="HeadroomOptions.NoiseLinePercent"/>）。</summary>
    public int AboveNoise { get; set; }

    public double SumDelta { get; set; }

    public double SumDeltaPercent { get; set; }

    public int OutsideWindow { get; set; }
}

/// <summary>普查的逐点明细（1 槽）。</summary>
internal sealed class HeadroomCensusPointRow
{
    public string Set { get; set; } = "";

    public int Cast { get; set; }

    public long AtMs { get; set; }

    public bool InBurstWindow { get; set; }

    public string Selected { get; set; } = "";

    public int Domain { get; set; }

    public string Best { get; set; } = "";

    public double Baseline { get; set; }

    public double BestPrefix { get; set; }

    public double Delta { get; set; }

    public double DeltaPercent { get; set; }

    public string Structure { get; set; } = "";

    public bool AboveNoise { get; set; }
}

/// <summary>二阶表（链长 = Slots）的规模与哈希。</summary>
internal sealed class HeadroomTableRow
{
    public string FileSchema { get; set; } = "";

    public string File { get; set; } = "";

    public int Entries { get; set; }

    public int DistinctKeys { get; set; }

    public int DistinctCoarseKeys { get; set; }

    public int Duplicates { get; set; }

    /// <summary>同键不同序列的键数与样本。</summary>
    public int Conflicts { get; set; }

    public string[] ConflictSamples { get; set; } = [];

    public string Hash { get; set; } = "";

    public double BuildSeconds { get; set; }

    public int Replays { get; set; }
}

/// <summary>表的一条（逐点）。</summary>
internal sealed class HeadroomPointRow
{
    public string Set { get; set; } = "";

    public int Cast { get; set; }

    public long AtMs { get; set; }

    public long FirstAtMs { get; set; }

    public string Key { get; set; } = "";

    public string CoarseKey { get; set; } = "";

    public int Domain { get; set; }

    public double Baseline { get; set; }

    public double Best { get; set; }

    public double Delta { get; set; }

    public double DeltaPercent { get; set; }

    public int Leaves { get; set; }

    public string Sequence { get; set; } = "";

    public string Selected { get; set; } = "";

    public string Structure { get; set; } = "";

    public string StructureLabel { get; set; } = "";
}

/// <summary>一次整场运行（影子 / 采纳 / oracle）。</summary>
internal sealed class HeadroomAdoptRow
{
    public string Set { get; set; } = "";

    public string Mode { get; set; } = "";

    public double Prefix { get; set; }

    public double Whole { get; set; }

    public string DecisionHash { get; set; } = "";

    public int Segments { get; set; }

    public int Lookups { get; set; }

    public int Hits { get; set; }

    /// <summary>命中但第一格不在当场域里。</summary>
    public int Stale { get; set; }

    /// <summary>真的开始强制的次数。</summary>
    public int Forced { get; set; }

    /// <summary>第二格起对不上整串放弃的次数。</summary>
    public int Abandoned { get; set; }

    public int Diffs { get; set; }

    public double Delta { get; set; }

    public double DeltaPercent { get; set; }

    /// <summary>oracle 模式下锚点落空/错位的次数。</summary>
    public int AnchorMisses { get; set; }
}

/// <summary>逐点提前采纳（原轨迹上只改一个点）。</summary>
internal sealed class HeadroomEarlyRow
{
    public string Set { get; set; } = "";

    public int Cast { get; set; }

    public string Sequence { get; set; } = "";

    public double TableDelta { get; set; }

    public double RealizedDelta { get; set; }

    public double Prefix { get; set; }

    public bool Applied { get; set; }
}

/// <summary>判决行：三档读数与判决令牌（integrate / candidate / none）加一句中文理由。</summary>
internal sealed class HeadroomVerdictRow
{
    public double OfflineDelta { get; set; }

    public double OfflinePercent { get; set; }

    public double EarlyDelta { get; set; }

    public double EarlyPercent { get; set; }

    public double RealizedDelta { get; set; }

    public double RealizedPercent { get; set; }

    public double OracleDelta { get; set; }

    public double OraclePercent { get; set; }

    public string Verdict { get; set; } = "";

    public string Rationale { get; set; } = "";
}

/// <summary>一条自检。</summary>
internal sealed class HeadroomVerificationRow
{
    public string Name { get; set; } = "";

    public bool Ok { get; set; }

    public string Detail { get; set; } = "";
}
