using AEAssist.ACR.BardAI.Decision;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 基因组搜索（`search run --optimizer=discrete|cmaes`）的一份请求。
///
/// <para>
/// 与坐标下降的请求分开：坐标下降的 <c>--fit</c> / <c>--select</c> 是**数据集名**（走成对评估），
/// 基因组搜索的 <c>--fit</c> 是**套餐名**（走 episode 聚合），<c>--select</c> 仍是数据集名、
/// 只在收尾时花一次成对评估。混在一个 record 里会让「fit 到底是什么」变得靠注释才看得懂。
/// </para>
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
