namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 唯一的网络出口，测试与生产唯一的分叉点：单测因此可以不碰 socket、凭据与服务。
/// 故意不暴露 `HttpClient`：实现者只有一个。
/// </summary>
public interface IFFLogsTransport
{
    /// <summary>发一个请求。不吞异常、不改状态码：重试策略在 `FflogsGraphQlClient` 里，不在这里。</summary>
    Task<FFLogsHttpResponse> SendAsync(FFLogsHttpRequest request, CancellationToken cancellationToken);
}
