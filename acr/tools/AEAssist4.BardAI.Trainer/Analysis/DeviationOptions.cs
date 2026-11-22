namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze deviation` 的参数面。
///
/// <para>
/// 单独一份，不复用 <c>CliOptions</c>：本命令的 `--set` / `--landscape` / `--max-points` /
/// `--max-candidates` / `--max-replays` / `--prefix-ms` 都不在训练器通用参数表里，
/// 混进去只会让「未知选项」的报错面变宽。
/// </para>
/// </summary>
internal sealed class DeviationOptions
{
    /// <summary>研究口径放行（机制 profile 的未确认项）。</summary>
    public bool AllowResearch { get; set; }

    /// <summary>要测的集；默认三场参考集各 1 副本。</summary>
    public string[] Sets { get; set; } = ["reference", "reference-101", "reference-102"];

    /// <summary>尺子：`auto`（默认，按集名映射到 boss 轴）、`free` 或显式 boss id。</summary>
    public string Landscape { get; set; } = "auto";

    /// <summary>每类最多测多少个决策点。</summary>
    public int MaxPoints { get; set; } = 40;

    /// <summary>每个点最多偏离到几个候选（按 Gain 从高到低）。</summary>
    public int MaxCandidates { get; set; } = 6;

    /// <summary>全部强制重放的总预算。</summary>
    public int MaxReplays { get; set; } = 2000;

    /// <summary>
    /// 前缀口径的截止时刻（毫秒，从战斗开始算）：只统计这段内的伤害，重放仍跑副本原长。
    /// 0 = 整场。默认 170000（覆盖开场爆发与之后的爆发窗）。
    /// </summary>
    public int PrefixMs { get; set; } = 170_000;

    /// <summary>并行重放的线程数；默认留两个核给系统。</summary>
    public int Threads { get; set; } = Math.Max(1, Environment.ProcessorCount - 2);

    /// <summary>JSON 报告路径（相对仓库根）。</summary>
    public string OutputPath { get; set; } = "artifacts/reports/analysis/m4-deviation.json";

    /// <summary>Markdown 报告路径（相对仓库根）。</summary>
    public string MarkdownPath { get; set; } = "artifacts/analysis/m4-deviation.md";
}
