namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze headroom` 的报告（schema `headroom-v1`）：一类的「逐点上界 → 单点采纳 → 同时采纳整场」
/// 三档读数，外加影子运行与自检。
///
/// <para>
/// 三档的定义与 `analyze apex-shadow` 逐字一致（见 <see cref="ApexShadowReport"/>）：
/// <c>Offline</c> 是逐点差额相加（各点互斥，兑现不了）、<c>Early</c> 是在原轨迹上只改一个点、
/// <c>Realized</c> 是整场采纳后重跑的前缀威力。判据只看 <c>Realized</c>。
/// </para>
/// </summary>
internal sealed class HeadroomReport
{
    /// <summary>这个报告属于哪一代 schema。</summary>
    public string Schema { get; set; } = "headroom-v1";

    /// <summary>生成时刻（本地时间，仅供人读；不进任何哈希）。</summary>
    public string GeneratedAt { get; set; } = "";

    /// <summary>等价命令行（供复现）。</summary>
    public string Command { get; set; } = "";

    /// <summary>测的类别令牌。</summary>
    public string Category { get; set; } = "";

    /// <summary>类别的人读标签。</summary>
    public string CategoryLabel { get; set; } = "";

    /// <summary>跑过的集。</summary>
    public string[] Sets { get; set; } = [];

    /// <summary>轴请求。</summary>
    public string Landscape { get; set; } = "";

    /// <summary>前缀窗口（毫秒）。</summary>
    public long PrefixMs { get; set; }

    /// <summary>截断跑余量（毫秒）。</summary>
    public int AdvanceSlackMs { get; set; }

    /// <summary>并行度。</summary>
    public int Threads { get; set; }

    /// <summary>单点重放上限。</summary>
    public int MaxReplays { get; set; }

    /// <summary>表的链长（格数）。</summary>
    public int Slots { get; set; }

    /// <summary>是否做了整场复核。</summary>
    public bool VerifyFullLength { get; set; }

    /// <summary>噪声线（百分点）。</summary>
    public double NoiseLinePercent { get; set; }

    /// <summary>三集基线前缀之和（百分比分母）。</summary>
    public double BaselinePrefix { get; set; }

    /// <summary>跑之前就写下的判据（数字出来之后不改）。</summary>
    public HeadroomCriteriaRow Criteria { get; set; } = new();

    /// <summary>逐集基线。</summary>
    public HeadroomBaselineRow[] Baselines { get; set; } = [];

    /// <summary>一类点的普查（1 槽，覆盖窗口内全部该类点）。</summary>
    public HeadroomCensusRow[] Census { get; set; } = [];

    /// <summary>普查的逐点明细。</summary>
    public HeadroomCensusPointRow[] CensusPoints { get; set; } = [];

    /// <summary>二阶表（链长 = <see cref="Slots"/>，只收普查里的命中点）。</summary>
    public HeadroomTableRow Table { get; set; } = new();

    /// <summary>表里的逐点明细。</summary>
    public HeadroomPointRow[] Points { get; set; } = [];

    /// <summary>影子运行（只记不选 ≠ 行为改变）。</summary>
    public HeadroomAdoptRow[] Shadow { get; set; } = [];

    /// <summary>键表整场采纳。</summary>
    public HeadroomAdoptRow[] Adopt { get; set; } = [];

    /// <summary>时刻锚定的整场同时采纳（oracle：知道每个点在什么时候）。</summary>
    public HeadroomAdoptRow[] Oracle { get; set; } = [];

    /// <summary>逐点提前采纳（原轨迹上只改一个点）。</summary>
    public HeadroomEarlyRow[] Early { get; set; } = [];

    /// <summary>判决。</summary>
    public HeadroomVerdictRow Verdict { get; set; } = new();

    /// <summary>自检。</summary>
    public HeadroomVerificationRow[] Verification { get; set; } = [];

    /// <summary>口径与限制。</summary>
    public string[] Notes { get; set; } = [];
}

/// <summary>跑之前写下的判据。</summary>
internal sealed class HeadroomCriteriaRow
{
    /// <summary>分档正文（三档效应量阈值；不是全仓判决线，判决看逐副本配对 Δ + 符号检验）。</summary>
    public string Text { get; set; } =
        "可兑现收益（整场同时采纳后重跑的前缀差 / 三集基线前缀之和）：≥1.0% 判继续；"
        + "0.3%~1.0% 判低优先级；<0.3% 判关闭。三档只是本报告对效应量的分档，不是接受/拒绝线；逐点上界与单点采纳只作对照，不作判据。";

    /// <summary>「继续」的阈值（百分点）。</summary>
    public double IntegratePercent { get; set; } = 1.0;

    /// <summary>噪声线（百分点）。</summary>
    public double NoisePercent { get; set; } = 0.3;
}

/// <summary>逐集基线读数。</summary>
internal sealed class HeadroomBaselineRow
{
    /// <summary>集名。</summary>
    public string Set { get; set; } = "";

    /// <summary>轴名。</summary>
    public string Landscape { get; set; } = "";

    /// <summary>轴文件（可为空）。</summary>
    public string? ScheduleFile { get; set; }

    /// <summary>轴文件 SHA-256（可为空）。</summary>
    public string? ScheduleHash { get; set; }

    /// <summary>前缀威力。</summary>
    public double Prefix { get; set; }

    /// <summary>整场威力。</summary>
    public double Whole { get; set; }

    /// <summary>决策哈希。</summary>
    public string DecisionHash { get; set; } = "";

    /// <summary>施放段数。</summary>
    public int Segments { get; set; }

    /// <summary>本类在窗口内的点数。</summary>
    public int CategoryPoints { get; set; }

    /// <summary>爆发窗表（人读）。</summary>
    public string PhaseWindows { get; set; } = "";

    /// <summary>相位表是否已声明。</summary>
    public bool PhaseDeclared { get; set; }

    /// <summary>「由轴文件派生」与「宿主投影」两侧不符的次数。</summary>
    public int PhaseMismatches { get; set; }
}

/// <summary>一集的普查读数：窗口内该类点有多少、其中多少个有正替代、多少个超噪声。</summary>
internal sealed class HeadroomCensusRow
{
    /// <summary>集名。</summary>
    public string Set { get; set; } = "";

    /// <summary>窗口内该类点数。</summary>
    public int Points { get; set; }

    /// <summary>最优 1 槽替代比基线好的点数。</summary>
    public int Positive { get; set; }

    /// <summary>超噪声点数（<see cref="HeadroomOptions.NoiseLinePercent"/>）。</summary>
    public int AboveNoise { get; set; }

    /// <summary>逐点差额之和（1 槽口径）。</summary>
    public double SumDelta { get; set; }

    /// <summary>逐点差额之和占该集前缀的百分比。</summary>
    public double SumDeltaPercent { get; set; }

    /// <summary>窗口外被跳过的点数（结构性为 0）。</summary>
    public int OutsideWindow { get; set; }
}

/// <summary>普查的逐点明细（1 槽）。</summary>
internal sealed class HeadroomCensusPointRow
{
    /// <summary>集名。</summary>
    public string Set { get; set; } = "";

    /// <summary>施放号。</summary>
    public int Cast { get; set; }

    /// <summary>决策时刻（段尾）。</summary>
    public long AtMs { get; set; }

    /// <summary>是否在爆发窗内。</summary>
    public bool InBurstWindow { get; set; }

    /// <summary>基线选中的动作。</summary>
    public string Selected { get; set; } = "";

    /// <summary>候选数。</summary>
    public int Domain { get; set; }

    /// <summary>1 槽最优替代的动作。</summary>
    public string Best { get; set; } = "";

    /// <summary>基线前缀（重放量出来的）。</summary>
    public double Baseline { get; set; }

    /// <summary>最优替代的前缀。</summary>
    public double BestPrefix { get; set; }

    /// <summary>差额。</summary>
    public double Delta { get; set; }

    /// <summary>差额占该集前缀的百分比。</summary>
    public double DeltaPercent { get; set; }

    /// <summary>替代的结构。</summary>
    public string Structure { get; set; } = "";

    /// <summary>超噪声与否。</summary>
    public bool AboveNoise { get; set; }
}

/// <summary>二阶表（链长 = Slots）的规模与哈希。</summary>
internal sealed class HeadroomTableRow
{
    /// <summary>表文件 schema。</summary>
    public string FileSchema { get; set; } = "";

    /// <summary>表文件路径。</summary>
    public string File { get; set; } = "";

    /// <summary>条目数。</summary>
    public int Entries { get; set; }

    /// <summary>不同键数。</summary>
    public int DistinctKeys { get; set; }

    /// <summary>不同粗键数。</summary>
    public int DistinctCoarseKeys { get; set; }

    /// <summary>同键同序列的条目数。</summary>
    public int Duplicates { get; set; }

    /// <summary>同键不同序列的键数。</summary>
    public int Conflicts { get; set; }

    /// <summary>冲突键样本。</summary>
    public string[] ConflictSamples { get; set; } = [];

    /// <summary>规范行哈希。</summary>
    public string Hash { get; set; } = "";

    /// <summary>建表墙钟（秒）。</summary>
    public double BuildSeconds { get; set; }

    /// <summary>建表重放次数。</summary>
    public int Replays { get; set; }
}

/// <summary>表的一条（逐点）。</summary>
internal sealed class HeadroomPointRow
{
    /// <summary>集名。</summary>
    public string Set { get; set; } = "";

    /// <summary>施放号。</summary>
    public int Cast { get; set; }

    /// <summary>段尾决策时刻。</summary>
    public long AtMs { get; set; }

    /// <summary>段首时刻（链从这里开始钉）。</summary>
    public long FirstAtMs { get; set; }

    /// <summary>状态键。</summary>
    public string Key { get; set; } = "";

    /// <summary>粗状态键。</summary>
    public string CoarseKey { get; set; } = "";

    /// <summary>段尾候选数。</summary>
    public int Domain { get; set; }

    /// <summary>基线前缀。</summary>
    public double Baseline { get; set; }

    /// <summary>表的最优前缀。</summary>
    public double Best { get; set; }

    /// <summary>差额。</summary>
    public double Delta { get; set; }

    /// <summary>差额百分比（该集前缀）。</summary>
    public double DeltaPercent { get; set; }

    /// <summary>叶子数。</summary>
    public int Leaves { get; set; }

    /// <summary>链的令牌。</summary>
    public string Sequence { get; set; } = "";

    /// <summary>基线选中的动作。</summary>
    public string Selected { get; set; } = "";

    /// <summary>替代的结构。</summary>
    public string Structure { get; set; } = "";

    /// <summary>结构标签。</summary>
    public string StructureLabel { get; set; } = "";
}

/// <summary>一次整场运行（影子 / 采纳 / oracle）。</summary>
internal sealed class HeadroomAdoptRow
{
    /// <summary>集名。</summary>
    public string Set { get; set; } = "";

    /// <summary>模式。</summary>
    public string Mode { get; set; } = "";

    /// <summary>前缀威力。</summary>
    public double Prefix { get; set; }

    /// <summary>整场威力。</summary>
    public double Whole { get; set; }

    /// <summary>决策哈希。</summary>
    public string DecisionHash { get; set; } = "";

    /// <summary>GCD 决策段数。</summary>
    public int Segments { get; set; }

    /// <summary>查过表的段数。</summary>
    public int Lookups { get; set; }

    /// <summary>命中的段数。</summary>
    public int Hits { get; set; }

    /// <summary>命中但第一格不在当场域里。</summary>
    public int Stale { get; set; }

    /// <summary>真的开始强制的次数。</summary>
    public int Forced { get; set; }

    /// <summary>第二格起对不上整串放弃的次数。</summary>
    public int Abandoned { get; set; }

    /// <summary>与内层选择不同的次数。</summary>
    public int Diffs { get; set; }

    /// <summary>前缀差。</summary>
    public double Delta { get; set; }

    /// <summary>前缀差百分比（该集前缀）。</summary>
    public double DeltaPercent { get; set; }

    /// <summary>oracle 模式下锚点落空/错位的次数。</summary>
    public int AnchorMisses { get; set; }
}

/// <summary>逐点提前采纳（原轨迹上只改一个点）。</summary>
internal sealed class HeadroomEarlyRow
{
    /// <summary>集名。</summary>
    public string Set { get; set; } = "";

    /// <summary>施放号。</summary>
    public int Cast { get; set; }

    /// <summary>链的令牌。</summary>
    public string Sequence { get; set; } = "";

    /// <summary>表内差额。</summary>
    public double TableDelta { get; set; }

    /// <summary>整场重跑实得的前缀差。</summary>
    public double RealizedDelta { get; set; }

    /// <summary>前缀威力。</summary>
    public double Prefix { get; set; }

    /// <summary>是否真的强制。</summary>
    public bool Applied { get; set; }
}

/// <summary>判决行。</summary>
internal sealed class HeadroomVerdictRow
{
    /// <summary>逐点上界（威力）。</summary>
    public double OfflineDelta { get; set; }

    /// <summary>逐点上界百分比。</summary>
    public double OfflinePercent { get; set; }

    /// <summary>单点采纳合计（威力）。</summary>
    public double EarlyDelta { get; set; }

    /// <summary>单点采纳合计百分比。</summary>
    public double EarlyPercent { get; set; }

    /// <summary>同时采纳（键表）实得（威力）。</summary>
    public double RealizedDelta { get; set; }

    /// <summary>同时采纳（键表）实得百分比。</summary>
    public double RealizedPercent { get; set; }

    /// <summary>同时采纳（时刻锚定 oracle）实得（威力）。</summary>
    public double OracleDelta { get; set; }

    /// <summary>同时采纳（oracle）实得百分比。</summary>
    public double OraclePercent { get; set; }

    /// <summary>判决令牌：integrate / candidate / none。</summary>
    public string Verdict { get; set; } = "";

    /// <summary>判决理由（中文，一句话）。</summary>
    public string Rationale { get; set; } = "";
}

/// <summary>一条自检。</summary>
internal sealed class HeadroomVerificationRow
{
    /// <summary>自检名。</summary>
    public string Name { get; set; } = "";

    /// <summary>是否通过。</summary>
    public bool Ok { get; set; }

    /// <summary>读数。</summary>
    public string Detail { get; set; } = "";
}
