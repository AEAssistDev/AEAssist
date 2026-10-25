namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一次 HTTP 请求的纯值形状。**body 是字符串而不是流**：GraphQL 与 OAuth 的请求体都很小，
/// 用流只会让替身难写；真机上 `HttpClientTransport` 负责把它编码成 UTF-8。
/// </summary>
/// <param name="Uri">目标地址。</param>
/// <param name="Body">请求体原文（JSON 或表单编码）。</param>
/// <param name="Headers">附加头；`Content-Type` 与 `Authorization` 也走这里，不另开参数。</param>
public sealed record FFLogsHttpRequest(
    Uri Uri,
    string Body,
    IReadOnlyList<KeyValuePair<string, string>>? Headers = null)
{
    /// <summary>JSON 请求（GraphQL 用）：带 `Content-Type: application/json`。</summary>
    public static FFLogsHttpRequest Json(Uri uri, string body, params KeyValuePair<string, string>[] headers) =>
        new(uri, body, WithContentType("application/json", headers));

    /// <summary>表单请求（OAuth 取票用）：带 `Content-Type: application/x-www-form-urlencoded`。</summary>
    public static FFLogsHttpRequest Form(Uri uri, string body, params KeyValuePair<string, string>[] headers) =>
        new(uri, body, WithContentType("application/x-www-form-urlencoded", headers));

    private static IReadOnlyList<KeyValuePair<string, string>> WithContentType(
        string contentType,
        KeyValuePair<string, string>[] headers)
    {
        var all = new List<KeyValuePair<string, string>>(headers.Length + 1);
        for (var index = 0; index < headers.Length; index++)
        {
            // 调用方自己给了 Content-Type 就以它为准（替身与真机都要能表达"故意写错"的用例）。
            if (string.Equals(headers[index].Key, "Content-Type", StringComparison.OrdinalIgnoreCase))
                return headers;
        }

        all.Add(new KeyValuePair<string, string>("Content-Type", contentType));
        all.AddRange(headers);
        return all;
    }
}
