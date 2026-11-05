namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>
/// 单条 DoT 的只读读数（计划 §4 D1–D2）。由调用方从世界读出（DoT 剩余经公开的 TryGetStatus 取得）。
/// </summary>
/// <param name="RemainingMs">DoT 剩余毫秒；不在场为 0。</param>
/// <param name="SnapshotMultiplier">目标身上这条 DoT 的快照倍率 M_old；不在场时调用方给 1。</param>
public readonly record struct LearnedDotReading(double RemainingMs, double SnapshotMultiplier);
