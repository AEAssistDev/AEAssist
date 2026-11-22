namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 一次 CMA-ES 运行的结果：最好点、最好分数、跑了几代、总共评估了多少个点。
///
/// <para>
/// 分数是「越大越好」的口径；<see cref="BestPoint"/> 是归一化到 [0,1] 的坐标，
/// 由调用方按各维区间反算成旋钮值再写进排班面。
/// </para>
/// </summary>
internal sealed record CmaEsRun(
    IReadOnlyList<double> BestPoint,
    double Best,
    int Generations,
    int Evaluations);
