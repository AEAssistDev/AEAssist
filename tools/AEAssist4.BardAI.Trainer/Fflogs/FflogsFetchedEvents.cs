namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一次下载的结果：事件 + 花掉的请求数。**请求数要跟着数据走**：配额是点数制，
/// 一份 6 分钟的战斗几十个请求，报告里不写这个数就不知道"抓 top-20 要多少配额"。
/// </summary>
/// <param name="Events">按 `timestamp` 升序、已去重。</param>
/// <param name="Requests">本次实际发出的 GraphQL 请求数。</param>
public sealed record FflogsFetchedEvents(IReadOnlyList<FflogsEvent> Events, int Requests);
