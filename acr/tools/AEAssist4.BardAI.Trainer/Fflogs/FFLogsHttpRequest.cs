namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一次 HTTP 请求的纯值形状。body 用字符串：GraphQL 与 OAuth 的请求体都很小，编码交给 `HttpClientTransport`。
/// </summary>
public sealed record FFLogsHttpRequest(
    Uri Uri,
    string Body,
    IReadOnlyList<KeyValuePair<string, string>>? Headers = null)
{
    public static FFLogsHttpRequest Json(Uri uri, string body, params KeyValuePair<string, string>[] headers) =>
        new(uri, body, WithContentType("application/json", headers));

    public static FFLogsHttpRequest Form(Uri uri, string body, params KeyValuePair<string, string>[] headers) =>
        new(uri, body, WithContentType("application/x-www-form-urlencoded", headers));

    private static IReadOnlyList<KeyValuePair<string, string>> WithContentType(
        string contentType,
        KeyValuePair<string, string>[] headers)
    {
        var all = new List<KeyValuePair<string, string>>(headers.Length + 1);
        for (var index = 0; index < headers.Length; index++)
        {
            // 调用方给了 Content-Type 就原样用（替身要能表达"故意写错"的用例）。
            if (string.Equals(headers[index].Key, "Content-Type", StringComparison.OrdinalIgnoreCase))
                return headers;
        }

        all.Add(new KeyValuePair<string, string>("Content-Type", contentType));
        all.AddRange(headers);
        return all;
    }
}
