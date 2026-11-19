namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze apex` 的参数面：三槽穷举的视界、点数上限、前缀口径与报告落点。
///
/// <para>
/// 与 `analyze deviation` 的参数面分开：那边管的是「一个点换一个候选」，这边管的是
/// 「连续三格怎么排」，共用一套 <c>--set/--landscape/--prefix-ms/--threads</c> 的名字但它有自己的默认值，
/// 混成一份会让两边互相改默认。
/// </para>
/// </summary>
internal sealed class ApexSpikeOptions
{
    /// <summary>研究口径放行（机制 profile 的未确认项）。</summary>
    public bool AllowResearch { get; set; }

    /// <summary>要测的集；默认三场参考集各 1 副本。</summary>
    public string[] Sets { get; set; } = ["reference", "reference-101", "reference-102"];

    /// <summary>尺子：`auto`（默认，按集名映射到 boss 轴）、`free` 或显式 boss id。</summary>
    public string Landscape { get; set; } = "auto";

    /// <summary>每集最多搜多少个「基线选了 apex/blast」的点。0 = 不限（仍受 MaxReplays 约束）。</summary>
    public int MaxChosenPointsPerSet { get; set; } = 8;

    /// <summary>每集最多搜多少个「本可以打 apex/blast 但没打」的点（等距抽样）。</summary>
    public int MaxMissedPointsPerSet { get; set; } = 2;

    /// <summary>视界（连续 GCD 格数）。3 = 当前选择 + 后面两格。</summary>
    public int Horizon { get; set; } = 3;

    /// <summary>前缀口径的截止时刻（毫秒，从战斗开始算）；0 = 整场。</summary>
    public int PrefixMs { get; set; } = 170_000;

    /// <summary>搜索重放的世界推进余量：推进到 <c>PrefixMs + AdvanceSlackMs</c> 就停。</summary>
    public int AdvanceSlackMs { get; set; } = 5_000;

    /// <summary>并行重放的线程数；默认留两个核给系统。</summary>
    public int Threads { get; set; } = Math.Max(1, Environment.ProcessorCount - 2);

    /// <summary>重放预算（搜索 + 整场复核）；超过就报错而不是静默截断。</summary>
    public int MaxReplays { get; set; } = 40_000;

    /// <summary>是否用整场重放复核每个点的赢家（默认开；关掉只影响证据强度，不影响搜到的读数）。</summary>
    public bool VerifyFullLength { get; set; } = true;

    /// <summary>JSON 报告路径（相对仓库根）。</summary>
    public string OutputPath { get; set; } = "artifacts/reports/analysis/apex-spike.json";

    /// <summary>Markdown 报告路径（相对仓库根）。</summary>
    public string MarkdownPath { get; set; } = "artifacts/analysis/apex-spike.md";
}
