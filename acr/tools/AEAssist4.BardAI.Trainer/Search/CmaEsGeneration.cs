namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// CMA-ES 的一代账目：这一代评估了几个点、最好/均值/标准差各是多少、最好点在哪。
/// 分数是越大越好的口径（episode 的 120 秒归一化目标值）。
/// </summary>
internal sealed record CmaEsGeneration(
    int Index,
    int Evaluations,
    double Best,
    double Mean,
    double Stdev,
    IReadOnlyList<double> BestPoint);
