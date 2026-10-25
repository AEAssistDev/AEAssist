using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 按 2 分钟切窗 + `nextPageTimestamp` 翻页，把一场战斗的事件拉全。
///
/// 三处必须自己做的（服务端不会替你做）：
///   * **切窗**：单页上限 10000 条，长战斗一页装不下；按 2 分钟切，相邻窗之间必然重叠，
///     所以要去重（键是"时刻 + 类型 + 来源 + 动作 + packetID"，见 <see cref="KeyOf"/>）；
///   * **去重后排序**：并发/多窗拼起来的顺序是乱的，重放要求严格按时间走；
///   * **请求预算**：配额是点数制，跑 top-20 之前得知道一份要多少点，所以数请求并在超预算时停下。
///
/// 串行发请求（不走 ffreplay 的 10 路并发）：抓数据是低频操作，确定性比吞吐值钱。
/// </summary>
public sealed class FflogsEventFetcher
{
    private const long ChunkMs = 120_000;

    private readonly FflogsGraphQlClient _client;

    /// <summary>构造。</summary>
    public FflogsEventFetcher(FflogsGraphQlClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>
    /// 拉 `[startTime, endTime)` 的全部事件。`maxRequests` 是硬预算，超了当场抛（不是截断）。
    /// </summary>
    public async Task<FflogsFetchedEvents> FetchAsync(
        string reportCode,
        int fightId,
        long startTime,
        long endTime,
        int maxRequests,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportCode);
        if (endTime <= startTime)
            throw new ArgumentException($"Fight window is empty: [{startTime}, {endTime}).");
        if (maxRequests <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxRequests));

        var variables = new Dictionary<string, object?> { ["code"] = reportCode };
        var collected = new List<FflogsEvent>();
        var seen = new HashSet<(long, string, long, long, long)>();
        var requests = 0;

        for (var chunkStart = startTime; chunkStart < endTime; chunkStart += ChunkMs)
        {
            var chunkEnd = Math.Min(chunkStart + ChunkMs, endTime);
            long? pageStart = chunkStart;

            while (pageStart is { } from && from < chunkEnd)
            {
                if (requests >= maxRequests)
                {
                    throw new FflogsRequestException(
                        $"Event fetch stopped at the request budget of {maxRequests} requests. " +
                        "Raise --max-requests to finish this fight, or narrow the window.");
                }

                var data = await _client
                    .QueryAsync(FflogsQueries.Events(fightId, from, chunkEnd), variables, cancellationToken)
                    .ConfigureAwait(false);
                requests++;

                var page = ReadPage(data, out var nextPage);
                for (var index = 0; index < page.Count; index++)
                {
                    var (raw, element) = (page[index].Raw, page[index].Event);
                    if (seen.Add(KeyOf(element)))
                        collected.Add(element.Validate(index, raw));
                }

                pageStart = nextPage;
            }
        }

        collected.Sort(static (left, right) => (left.Timestamp ?? 0).CompareTo(right.Timestamp ?? 0));
        return new FflogsFetchedEvents(collected, requests);
    }

    // 去重键：时刻是最重要的那个；其余四项让"同一时刻的多个事件"不会互相吃掉。
    private static (long, string, long, long, long) KeyOf(FflogsEvent item) => (
        item.Timestamp ?? 0,
        item.Type ?? string.Empty,
        item.SourceId ?? 0,
        item.Ability?.Guid ?? 0,
        item.PacketId ?? 0);

    private static List<(string Raw, FflogsEvent Event)> ReadPage(JsonElement data, out long? nextPageTimestamp)
    {
        var report = FflogsPayload.Report(data);
        if (!report.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Object)
            throw new FflogsRequestException("FFLogs response has no events element.");

        var page = new List<(string Raw, FflogsEvent Event)>();
        if (events.TryGetProperty("data", out var array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in array.EnumerateArray())
            {
                var raw = element.GetRawText();
                page.Add((raw, FflogsPayload.Deserialize<FflogsEvent>(element)));
            }
        }

        nextPageTimestamp = events.TryGetProperty("nextPageTimestamp", out var next)
            && next.ValueKind == JsonValueKind.Number
            && next.TryGetDouble(out var value)
                ? (long)value
                : null;

        return page;
    }
}
