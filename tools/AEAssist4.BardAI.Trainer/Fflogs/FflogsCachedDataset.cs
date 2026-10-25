namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一份已经落到磁盘上的数据集：元信息 + actor 表 + 事件流。**读一次就是一次完整的下载**，
/// 后续所有消费者（探针、导入、脚本）都只吃这个对象，不再各自去请求。
/// </summary>
/// <param name="Meta">这份数据的来历。</param>
/// <param name="Actors">报告里的 actor（用来认诗人自己）。</param>
/// <param name="Events">按时间升序的事件流。</param>
public sealed record FflogsCachedDataset(
    FflogsDatasetMeta Meta,
    IReadOnlyList<FflogsActor> Actors,
    IReadOnlyList<FflogsEvent> Events);
