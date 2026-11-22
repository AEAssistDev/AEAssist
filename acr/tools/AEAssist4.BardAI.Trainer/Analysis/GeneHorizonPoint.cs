namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 同一条模式在一个视野长度（horizon）上的读数：可评条数与总悔值。缺席就是 0 条、悔值记 NaN。
/// </summary>
internal sealed record GeneHorizonPoint(int Horizon, int Support, double TotalRegret);
