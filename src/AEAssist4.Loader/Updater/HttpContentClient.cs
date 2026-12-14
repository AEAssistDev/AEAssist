using System;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace AEAssist4.Loader.Updater;

internal sealed class ManifestFetchResult
{
    public required HttpStatusCode StatusCode { get; init; }

    public bool NotModified { get; init; }

    public byte[]? Body { get; init; }

    public string? ETag { get; init; }
}

// 更新器的 HTTP 接缝：清单读取限流，文件下载边写边算 SHA-256。
// 只被 RuntimeUpdateService / UpdateInstaller 在后台任务里调用。
[SuppressMessage(
    "AEAssist4",
    "AEAS0010",
    Justification = "Content update runs before Core starts and must use async HTTP on a background task.")]
internal sealed class HttpContentClient : IDisposable
{
    private const int DownloadBufferSize = 128 * 1024;

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(100);

    private readonly HttpClient _http;

    public HttpContentClient(string userAgent)
        : this(userAgent, null)
    {
    }

    internal HttpContentClient(string userAgent, HttpMessageHandler? handler)
    {
        _http = new HttpClient(handler ?? CreateDefaultHandler(), disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        try
        {
            _http.DefaultRequestHeaders.Add("User-Agent", userAgent);
        }
        catch
        {
            _http.Dispose();
            throw;
        }
    }

    private static SocketsHttpHandler CreateDefaultHandler() => new()
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectTimeout = TimeSpan.FromSeconds(30),
    };

    public async Task<ManifestFetchResult> GetManifestAsync(Uri uri, string? etag, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.ParseAdd("application/json");
        if (!string.IsNullOrWhiteSpace(etag))
            request.Headers.TryAddWithoutValidation("If-None-Match", etag);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);

        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            return new ManifestFetchResult
            {
                StatusCode = response.StatusCode,
                NotModified = true,
                ETag = etag,
            };
        }

        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadErrorDetailAsync(response, timeout.Token).ConfigureAwait(false);
            throw new UpdateHttpException(
                (int)response.StatusCode,
                $"Manifest request failed with HTTP {(int)response.StatusCode} ({response.ReasonPhrase}). {detail}".Trim());
        }

        // 响应头到达后，清单正文仍受请求超时和大小上限约束。
        await response.Content.LoadIntoBufferAsync(UpdateManifestParser.MaxManifestBytes, timeout.Token).ConfigureAwait(false);
        var body = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);

        return new ManifestFetchResult
        {
            StatusCode = response.StatusCode,
            Body = body,
            ETag = response.Headers.ETag?.Tag,
        };
    }

    public async Task<long> DownloadToAsync(
        Uri uri,
        string destinationPath,
        long expectedSize,
        string expectedSha256,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);

        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadErrorDetailAsync(response, timeout.Token).ConfigureAwait(false);
            throw new UpdateHttpException(
                (int)response.StatusCode,
                $"Download failed with HTTP {(int)response.StatusCode} for {uri}. {detail}".Trim());
        }

        var contentLength = response.Content.Headers.ContentLength;
        if (contentLength is > 0 && contentLength != expectedSize)
        {
            throw new UpdateException(
                $"Remote size {contentLength} does not match the manifest size {expectedSize} for {uri}.");
        }

        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        long total = 0;
        long lastReported = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(DownloadBufferSize);

        try
        {
            var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await using var sourceLifetime = source.ConfigureAwait(false);
            var target = new FileStream(
                destinationPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                DownloadBufferSize,
                FileOptions.SequentialScan | FileOptions.Asynchronous);
            await using var targetLifetime = target.ConfigureAwait(false);

            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, DownloadBufferSize), timeout.Token).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                hash.AppendData(buffer, 0, read);
                total += read;

                if (total > expectedSize)
                {
                    throw new UpdateException(
                        $"Downloaded content exceeds the manifest size {expectedSize} for {uri}.");
                }

                if (total - lastReported >= 1024 * 1024)
                {
                    lastReported = total;
                    progress?.Report(total);
                }
            }

            await target.FlushAsync(timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            TryDelete(destinationPath);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        var actualSha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
        if (total != expectedSize || !string.Equals(actualSha256, expectedSha256, StringComparison.Ordinal))
        {
            TryDelete(destinationPath);
            throw new UpdateHashMismatchException(
                $"SHA-256 mismatch for {uri}: expected {expectedSha256}, got {actualSha256} ({total} bytes).");
        }

        progress?.Report(total);
        return total;
    }

    public void Dispose() => _http.Dispose();

    private static async Task<string> ReadErrorDetailAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (bytes.Length == 0)
                return string.Empty;

            var length = Math.Min(bytes.Length, 512);
            return System.Text.Encoding.UTF8.GetString(bytes, 0, length).ReplaceLineEndings(" ").Trim();
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException)
        {
            return string.Empty;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 临时文件删不掉会在下次启动清理。
        }
    }
}
