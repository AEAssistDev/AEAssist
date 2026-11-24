namespace AEAssist4.BardAI.Trainer;

/// <summary>一次可复现 episode 的全部外部输入：种子（= 场景变体 id，不是随机数）、分区、推演参数与轨迹路径。</summary>
/// <param name="Split">调用者声明的分区；必须与 <see cref="EpisodeSplits.Of"/> 一致，否则 <see cref="EpisodeSuite.Run"/> 抛。</param>
/// <param name="TracePath">写 JSONL 的路径；null = 不落盘。</param>
public readonly record struct EpisodeRunOptions(
    int Seed,
    EpisodeSplit Split,
    EpisodeOptions Episode,
    string? TracePath = null,
    bool Bootstrap = false);
