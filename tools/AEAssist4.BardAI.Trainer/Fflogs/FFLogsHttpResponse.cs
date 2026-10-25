namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一次 HTTP 应答的纯值形状。**状态码不在这里翻译成异常**：429 该不该退避、401 该不该重取票，
/// 是 `FflogsGraphQlClient` 的知识，替身也不该替它判断。
///
/// `Headers` 保留原文是因为 FFLogs 的配额信息在 `x-ratelimit-*` 头上，探针要读到它。
/// </summary>
/// <param name="StatusCode">HTTP 状态码。</param>
/// <param name="Body">应答体原文（错误诊断要原文，不要只看状态码）。</param>
/// <param name="Headers">应答头。</param>
public sealed record FFLogsHttpResponse(
    int StatusCode,
    string Body,
    IReadOnlyList<KeyValuePair<string, string>>? Headers = null)
{
    /// <summary>2xx 才算成功；3xx 在这里也算失败（HttpClient 默认已跟完重定向）。</summary>
    public bool IsSuccess => StatusCode is >= 200 and < 300;

    /// <summary>按名字取头（忽略大小写）；没有就 null。</summary>
    public string? Header(string name)
    {
        var headers = Headers;
        if (headers is null)
            return null;

        for (var index = 0; index < headers.Count; index++)
        {
            if (string.Equals(headers[index].Key, name, StringComparison.OrdinalIgnoreCase))
                return headers[index].Value;
        }

        return null;
    }

    /// <summary>诊断用：状态码 + 掐短的应答体。**调用方负责不要把凭据放进 body**。</summary>
    public string Describe()
    {
        var body = Body.Length > 400 ? Body[..400] + "..." : Body;
        return $"HTTP {StatusCode} {body.ReplaceLineEndings(" ").Trim()}";
    }
}
