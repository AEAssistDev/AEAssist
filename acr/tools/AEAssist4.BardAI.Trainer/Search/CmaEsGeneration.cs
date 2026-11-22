namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// CMA-ES 的一代账目：这一代评估了几个点、最好/均值/标准差各是多少、最好点在哪。
///
/// <para>
/// 分数统一是「越大越好」（episode 的 120 秒归一化目标值），CMA-ES 内部按「越小越好」跑，
/// 所以在进出优化器的地方各取一次负号；账目里出现的永远是越大越好的那个数。
/// </para>
/// </summary>
internal sealed record CmaEsGeneration(
    int Index,
    int Evaluations,
    double Best,
    double Mean,
    double Stdev,
    IReadOnlyList<double> BestPoint);
