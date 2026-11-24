using System.Text;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 真机的 HTTP 出口。只用一个 `HttpClient`：配额是点数制，连接池打散后 TLS 开销会盖过请求本身。
/// 不覆盖系统代理，只把连接寿命钉住，避免长跑连到已被服务端断开的旧连接。
/// </summary>
public sealed class HttpClientTransport : IFFLogsTransport, IDisposable
{
    private readonly HttpClient _client;
    private readonly bool _ownsClient;

    /// <summary>默认构造：自建 `HttpClient`（超时 100 秒，连接寿命 5 分钟）。</summary>
    public HttpClientTransport()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };
        _client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(100) };
        _ownsClient = true;
    }

    /// <summary>注入构造（测试或调用方自己管 `HttpClient` 的生命周期）。</summary>
    public HttpClientTransport(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        _ownsClient = false;
    }

    /// <inheritdoc />
    public async Task<FFLogsHttpResponse> SendAsync(FFLogsHttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var message = new HttpRequestMessage(HttpMethod.Post, request.Uri)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(request.Body))
        };

        if (request.Headers is { } headers)
        {
            for (var index = 0; index < headers.Count; index++)
            {
                var (name, value) = (headers[index].Key, headers[index].Value);
                if (!message.Headers.TryAddWithoutValidation(name, value))
                    message.Content.Headers.TryAddWithoutValidation(name, value);
            }
        }

        using var response = await _client
            .SendAsync(message, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        var collected = new List<KeyValuePair<string, string>>();
        foreach (var header in response.Headers)
        {
            foreach (var value in header.Value)
                collected.Add(new KeyValuePair<string, string>(header.Key, value));
        }

        foreach (var header in response.Content.Headers)
        {
            foreach (var value in header.Value)
                collected.Add(new KeyValuePair<string, string>(header.Key, value));
        }

        return new FFLogsHttpResponse((int)response.StatusCode, body, collected);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsClient)
            _client.Dispose();
    }
}
