using System.Globalization;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// GraphQL 客户端。变量走 `variables` 不拼串（报告 code 里有引号就会变成注入）；
/// 401 只重取一次票（第二次还 401 就是凭据真不对）；503 不按 5xx 退避（见
/// <see cref="FflogsServiceUnavailableException"/>），其它 5xx 与 429 走 1/2/4/8 秒、共 4 次。
/// 退避用注入的 `delay`，测试不用真等。
/// </summary>
public sealed class FflogsGraphQlClient
{
    private const int MaxAttempts = 4;

    private readonly FflogsEndpoint _endpoint;
    private readonly IFFLogsTransport _transport;
    private readonly FflogsTokenProvider _tokens;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;


    public FflogsGraphQlClient(
        FflogsEndpoint endpoint,
        IFFLogsTransport transport,
        FflogsTokenProvider tokens,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(tokens);

        _endpoint = endpoint;
        _transport = transport;
        _tokens = tokens;
        _delay = delay ?? ((duration, token) => Task.Delay(duration, token));
    }

    /// <summary>本会话发出的 GraphQL 请求数（配额一阶近似）。</summary>
    public int RequestCount { get; private set; }

    /// <summary>发一条查询，返回 `data`（已 `Clone`）。`variables` 的值必须是 JSON 可序列化基础类型。</summary>
    public async Task<JsonElement> QueryAsync(
        string query,
        IReadOnlyDictionary<string, object?>? variables,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);

        var body = JsonSerializer.Serialize(new { query, variables });
        var attempts = 0;
        var tokenRefreshed = false;

        while (true)
        {
            attempts++;
            var token = await _tokens.GetAccessTokenAsync(false, cancellationToken).ConfigureAwait(false);
            var response = await _transport.SendAsync(
                    FFLogsHttpRequest.Json(
                        _endpoint.ApiV2Client,
                        body,
                        new KeyValuePair<string, string>("Authorization", "Bearer " + token)),
                    cancellationToken)
                .ConfigureAwait(false);

            RequestCount++;

            if (response.IsSuccess)
                return ReadData(response.Body);

            if (response.StatusCode == 401 && !tokenRefreshed)
            {
                // 票被服务端提前作废：重取一次，不等待（这次失败不是配额问题）。
                tokenRefreshed = true;
                _tokens.Invalidate();
                attempts--;
                continue;
            }

            if (response.StatusCode == 503)
            {
                if (attempts >= 2)
                {
                    throw new FflogsServiceUnavailableException(
                        "FFLogs is answering HTTP 503 (service maintenance). Do not retry now: " +
                        "nothing about this request will change until the service is back. " +
                        response.Describe());
                }

                await _delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (response.StatusCode == 429 || response.StatusCode >= 500)
            {
                if (attempts >= MaxAttempts)
                    throw new FflogsRequestException($"FFLogs request failed after {attempts} attempts: {response.Describe()}");

                await _delay(Backoff(response, attempts), cancellationToken).ConfigureAwait(false);
                continue;
            }

            throw new FflogsRequestException($"FFLogs request failed: {response.Describe()}");
        }
    }

    private static TimeSpan Backoff(FFLogsHttpResponse response, int attempts)
    {
        var retryAfter = response.Header("Retry-After");
        if (!string.IsNullOrWhiteSpace(retryAfter)
            && double.TryParse(retryAfter.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            && seconds is > 0 and <= 120)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return TimeSpan.FromSeconds(Math.Min(8, Math.Pow(2, attempts - 1)));
    }

    private static JsonElement ReadData(string body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException exception)
        {
            var trimmed = body.Length > 400 ? body[..400] + "..." : body;
            throw new FflogsRequestException(
                $"FFLogs response is not JSON: {trimmed.ReplaceLineEndings(" ").Trim()}", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("errors", out var errors)
                && errors.ValueKind == JsonValueKind.Array
                && errors.GetArrayLength() > 0)
            {
                var messages = new List<string>(errors.GetArrayLength());
                foreach (var error in errors.EnumerateArray())
                {
                    messages.Add(error.ValueKind == JsonValueKind.Object
                        && error.TryGetProperty("message", out var message)
                        && message.ValueKind == JsonValueKind.String
                            ? message.GetString() ?? "(no message)"
                            : error.ToString());
                }

                throw new FflogsQueryException("FFLogs GraphQL error: " + string.Join(" | ", messages));
            }

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var data))
                throw new FflogsRequestException("FFLogs response has no data element.");

            return data.Clone();
        }
    }
}
