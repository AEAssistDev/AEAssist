namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze apex-shadow` 的参数面：与 `analyze apex` 同名同义的选项，外加表文件位置。
/// </summary>
internal sealed class ApexShadowOptions
{
    /// <summary>要跑的参考集。</summary>
    public string[] Sets { get; set; } = ["reference", "reference-101", "reference-102"];

    /// <summary>轴选择：自由轴 / 自动 / 具体 bossId。</summary>
    public string Landscape { get; set; } = "auto";

    /// <summary>前缀窗口；0 表示读整场。</summary>
    public int PrefixMs { get; set; } = 170_000;

    /// <summary>截断跑相对前缀多推的余量（毫秒）。</summary>
    public int AdvanceSlackMs { get; set; } = 5_000;

    /// <summary>并行度。</summary>
    public int Threads { get; set; } = Math.Max(1, Environment.ProcessorCount - 2);

    /// <summary>单点重放上限（防止域爆炸）。</summary>
    public int MaxReplays { get; set; } = 40_000;

    /// <summary>每集最多建多少个点；0 表示全部 chosen 点。</summary>
    public int MaxPointsPerSet { get; set; }

    /// <summary>是否对赢家做整场复核。</summary>
    public bool VerifyFullLength { get; set; } = true;

    /// <summary>研究门：没有它不许跑（这套东西动辄上万次重放）。</summary>
    public bool AllowResearch { get; set; }

    /// <summary>可达状态离线表落盘位置。</summary>
    public string TablePath { get; set; } = ApexShadowCommand.DefaultTablePath;

    /// <summary>报告 JSON 落盘位置。</summary>
    public string OutputPath { get; set; } = "artifacts/reports/analysis/apex-shadow.json";

    /// <summary>报告 Markdown 落盘位置。</summary>
    public string MarkdownPath { get; set; } = "artifacts/analysis/apex-shadow.md";
}
