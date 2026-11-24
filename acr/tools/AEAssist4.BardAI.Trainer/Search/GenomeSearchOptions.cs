using AEAssist.ACR.BardAI.Decision;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 基因组搜索（`search run --optimizer=discrete|cmaes`）的一份请求。
///
/// 与坐标下降的请求分开：坐标下降的 <c>--fit</c> 是数据集名（走成对评估），基因组搜索的 <c>--fit</c> 是套餐名
/// （走 episode 聚合），<c>--select</c> 仍是数据集名、只在收尾时花一次成对评估。
/// </summary>
internal sealed record GenomeSearchOptions(
    GenomeOptimizer Optimizer,
    string SpacePath,
    SearchSpace Space,
    string GeneratedOn,
    string? ChampionPath,
    string FitSuite,
    string? SelectSet,
    string? VerifySet,
    int Copies,
    string Landscape,
    BardConstraintProfile Profile,
    int Threads,
    ulong Seed,
    int Generations,
    int MaxPoints,
    string LogPath,
    string? ChampionOutPath,
    string? GenomeReportPath);
