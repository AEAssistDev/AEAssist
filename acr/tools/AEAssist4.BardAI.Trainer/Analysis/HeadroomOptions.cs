namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze headroom` 的参数面：与 `analyze apex-shadow` 同名同义，另加「测哪一类」。
/// </summary>
internal sealed class HeadroomOptions
{
    /// <summary>仓库效应量下限（百分点，历史命名 NoiseLine）；只用来决定哪些点算「命中点」进二阶表，不是判决线。</summary>
    public double NoiseLinePercent { get; set; } = DeviationRules.NoiseLinePercent;

    /// <summary>要跑的参考集。</summary>
    public string[] Sets { get; set; } = ["reference", "reference-101", "reference-102"];

    /// <summary>轴选择：自由轴 / 自动 / 具体 bossId。</summary>
    public string Landscape { get; set; } = "auto";

    /// <summary>测哪一类：`dot-refresh` 或 `burst-gcd`（一次一类，表才同质）。</summary>
    public string Category { get; set; } = "";

    /// <summary>前缀窗口；0 表示读整场。</summary>
    public int PrefixMs { get; set; } = 170_000;

    /// <summary>截断跑相对前缀多推的余量（毫秒）。</summary>
    public int AdvanceSlackMs { get; set; } = 5_000;

    /// <summary>并行度。</summary>
    public int Threads { get; set; } = Math.Max(1, Environment.ProcessorCount - 2);

    /// <summary>单点重放上限（防止域爆炸）。</summary>
    public int MaxReplays { get; set; } = 40_000;

    /// <summary>每集最多测多少个点；0 表示全部。</summary>
    public int MaxPointsPerSet { get; set; }

    /// <summary>表的链长（格数）：2 = 「这一格 + 下一格」的替换，与观测到的替代结构同尺度。</summary>
    public int Slots { get; set; } = 2;

    /// <summary>是否对赢家做整场复核。</summary>
    public bool VerifyFullLength { get; set; } = true;

    /// <summary>研究门：没有它不许跑（这套东西动辄上千次重放）。</summary>
    public bool AllowResearch { get; set; }

    /// <summary>可达状态离线表落盘位置。</summary>
    public string TablePath { get; set; } = "";

    /// <summary>报告 JSON 落盘位置。</summary>
    public string OutputPath { get; set; } = "";

    /// <summary>读数 Markdown 落盘位置。</summary>
    public string MarkdownPath { get; set; } = "";
}
