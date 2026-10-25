namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 唯一的网络出口。**这是测试与生产唯一的分叉点**：所有 HTTP 都从这里走，所以单测可以完全不碰
/// socket、不碰凭据、不碰维护中的 fflogs 服务（2026-10-24 实测四个端点都是 503）。
///
/// 故意不暴露 `HttpClient`：实现者只有一个，替身也不会去解释 `HttpClientHandler` 的行为。
/// </summary>
public interface IFFLogsTransport
{
    /// <summary>发一个请求。**不吞异常、不改状态码**：重试策略在 `FflogsGraphQlClient` 里，不在这里。</summary>
    Task<FFLogsHttpResponse> SendAsync(FFLogsHttpRequest request, CancellationToken cancellationToken);
}
