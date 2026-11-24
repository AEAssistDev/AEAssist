namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一次下载的结果：按 `timestamp` 升序、已去重的事件 + 实际发出的 GraphQL 请求数（配额是点数制）。
/// </summary>
public sealed record FflogsFetchedEvents(IReadOnlyList<FflogsEvent> Events, int Requests);
