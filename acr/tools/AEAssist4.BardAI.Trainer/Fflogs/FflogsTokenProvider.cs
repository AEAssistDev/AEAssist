using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 取票 + 缓存。票有效期 1 小时，抓一次 top-20 要几十个请求，所以票落在 json 文件里，提前 60 秒过期。
/// 缓存文件坏了就当没有（重新取票）；`Invalidate` 给 401 用——票被服务端提前作废时第二次取票必须真的发出去。
/// `expires_in` 的单位是秒，不是毫秒。
/// </summary>
public sealed class FflogsTokenProvider
{
    private const int ExpirySafetySeconds = 60;

    private readonly FflogsEndpoint _endpoint;
    private readonly FflogsCredentials _credentials;
    private readonly IFFLogsTransport _transport;
    private readonly Func<DateTimeOffset> _clock;
    private string? _cachedToken;
    private DateTimeOffset _cachedExpiresAt;

    /// <summary>构造。</summary>
    /// <param name="cachePath">票缓存文件；null = 纯内存（测试用）。</param>
    /// <param name="clock">时间源（测试给固定钟）。</param>
    public FflogsTokenProvider(
        FflogsEndpoint endpoint,
        FflogsCredentials credentials,
        string? cachePath,
        IFFLogsTransport transport,
        Func<DateTimeOffset> clock)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(clock);

        _endpoint = endpoint;
        _credentials = credentials;
        _transport = transport;
        _clock = clock;
        CachePath = string.IsNullOrWhiteSpace(cachePath) ? null : Path.GetFullPath(cachePath);
    }

    /// <summary>票缓存文件；null = 只在内存里。</summary>
    public string? CachePath { get; }

    /// <summary>丢掉缓存（401 之后调）。不删文件：下一次 `GetAccessTokenAsync` 会覆盖它。</summary>
    public void Invalidate()
    {
        _cachedToken = null;
        _cachedExpiresAt = default;
    }

    /// <summary>拿票。命中未过期缓存就不发请求；`forceRefresh` 时跳过内存与文件缓存。</summary>
    public async Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (!forceRefresh)
        {
            if (_cachedToken is not null && _clock() < _cachedExpiresAt)
                return _cachedToken;

            if (TryReadCacheFile(out var token, out var expiresAt) && _clock() < expiresAt)
            {
                _cachedToken = token;
                _cachedExpiresAt = expiresAt;
                return token;
            }
        }

        var fetched = await FetchAsync(cancellationToken).ConfigureAwait(false);
        _cachedToken = fetched.AccessToken;
        _cachedExpiresAt = fetched.ExpiresAt;
        WriteCacheFile(fetched);
        return fetched.AccessToken;
    }

    private async Task<FetchedToken> FetchAsync(CancellationToken cancellationToken)
    {
        var basic = Convert.ToBase64String(
            System.Text.Encoding.UTF8.GetBytes($"{_credentials.ClientId}:{_credentials.ClientSecret}"));

        var request = FFLogsHttpRequest.Form(
            _endpoint.Token,
            "grant_type=client_credentials",
            new KeyValuePair<string, string>("Authorization", "Basic " + basic));

        var response = await _transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccess)
        {
            // 503 是服务维护，不是密钥不对：两者必须分开报，否则维护期会让人以为凭据过期。
            if (response.StatusCode == 503)
            {
                throw new FflogsServiceUnavailableException(
                    "FFLogs is answering HTTP 503 on the token endpoint (service maintenance). " +
                    "Do not retry now and do not rotate the credentials. " + response.Describe());
            }

            // 应答体可能回显我们发出去的凭据，过一遍打码。
            throw new FflogsCredentialsException(
                $"FFLogs token request failed: {Redact(response.Describe())}");
        }

        long expiresInSeconds;
        string accessToken;
        try
        {
            using var document = JsonDocument.Parse(response.Body);
            var root = document.RootElement;
            if (!root.TryGetProperty("access_token", out var tokenElement)
                || tokenElement.ValueKind != JsonValueKind.String)
            {
                throw new FflogsCredentialsException("FFLogs token response has no access_token.");
            }

            accessToken = tokenElement.GetString() ?? string.Empty;
            expiresInSeconds = root.TryGetProperty("expires_in", out var expiresElement)
                && expiresElement.TryGetInt64(out var parsed)
                    ? parsed
                    : 3600;
        }
        catch (JsonException exception)
        {
            throw new FflogsCredentialsException(
                $"FFLogs token response is not JSON: {Redact(response.Describe())}", exception);
        }

        if (accessToken.Length == 0)
            throw new FflogsCredentialsException("FFLogs token response has an empty access_token.");

        var lifetime = TimeSpan.FromSeconds(Math.Max(1, expiresInSeconds - ExpirySafetySeconds));
        return new FetchedToken(accessToken, _clock() + lifetime);
    }

    private bool TryReadCacheFile(out string token, out DateTimeOffset expiresAt)
    {
        token = string.Empty;
        expiresAt = default;
        if (CachePath is not { } path || !File.Exists(path))
            return false;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.TryGetProperty("accessToken", out var tokenElement)
                && tokenElement.ValueKind == JsonValueKind.String
                && root.TryGetProperty("expiresAtUtc", out var expiresElement)
                && expiresElement.TryGetDateTimeOffset(out var parsed))
            {
                token = tokenElement.GetString() ?? string.Empty;
                expiresAt = parsed;
                return token.Length > 0;
            }
        }
        catch (JsonException)
        {
            // 坏文件 = 没有缓存。
        }
        catch (IOException)
        {
        }

        return false;
    }

    private void WriteCacheFile(FetchedToken fetched)
    {
        if (CachePath is not { } path)
            return;

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var payload = new TokenCacheFile(fetched.AccessToken, fetched.ExpiresAt);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(payload, TokenCacheFile.JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    private string Redact(string text)
    {
        var redacted = text.Replace(_credentials.ClientSecret, "<redacted>", StringComparison.Ordinal)
            .Replace(_credentials.ClientId, "<redacted>", StringComparison.Ordinal);
        return _cachedToken is { Length: > 0 } token
            ? redacted.Replace(token, "<redacted>", StringComparison.Ordinal)
            : redacted;
    }

    private sealed record FetchedToken(string AccessToken, DateTimeOffset ExpiresAt);

    private sealed record TokenCacheFile(
        [property: JsonPropertyName("accessToken")] string AccessToken,
        [property: JsonPropertyName("expiresAtUtc")] DateTimeOffset ExpiresAtUtc)
    {
        public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    }
}
