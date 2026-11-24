namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一次 HTTP 应答的纯值形状。状态码不翻译成异常：怎么处理是 `FflogsGraphQlClient` 的知识。
/// `Headers` 留原文，配额信息在 `x-ratelimit-*` 头里。
/// </summary>
public sealed record FFLogsHttpResponse(
    int StatusCode,
    string Body,
    IReadOnlyList<KeyValuePair<string, string>>? Headers = null)
{
    /// <summary>2xx 才算成功；3xx 也算失败（HttpClient 已跟完重定向）。</summary>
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

    /// <summary>诊断用：状态码 + 掐短的应答体；调用方别把凭据放进 body。</summary>
    public string Describe()
    {
        var body = Body.Length > 400 ? Body[..400] + "..." : Body;
        return $"HTTP {StatusCode} {body.ReplaceLineEndings(" ").Trim()}";
    }
}
