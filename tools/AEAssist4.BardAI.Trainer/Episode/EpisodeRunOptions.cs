namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一次可复现 episode 的**全部外部输入**：种子（= 场景变体 id，不是随机数）、分区、
/// 推演参数、可选的 JSONL 轨迹路径。
/// 世界仍然没有随机源——同 seed 两次必须逐位相同。
/// </summary>
/// <param name="Seed">确定性场景变体 id；同一 seed 永远落同一分区。</param>
/// <param name="Split">调用者声明的分区；必须与 <see cref="EpisodeSplits.Of"/> 一致。</param>
/// <param name="Episode">推演参数（时长/步长/起手/跑道）。</param>
/// <param name="TracePath">写 JSONL 的路径；null = 不落盘。</param>
/// <param name="Bootstrap">报告里是否做配对 bootstrap（只影响输出）。</param>
public readonly record struct EpisodeRunOptions(
    int Seed,
    EpisodeSplit Split,
    EpisodeOptions Episode,
    string? TracePath = null,
    bool Bootstrap = false);
