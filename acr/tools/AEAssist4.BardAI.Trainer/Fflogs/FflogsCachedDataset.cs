namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 已经落到磁盘的一份数据集：元信息 + actor 表 + 事件流。读一次即一次完整下载，后续消费者只吃它。
/// </summary>
public sealed record FflogsCachedDataset(
    FflogsDatasetMeta Meta,
    IReadOnlyList<FflogsActor> Actors,
    IReadOnlyList<FflogsEvent> Events);
