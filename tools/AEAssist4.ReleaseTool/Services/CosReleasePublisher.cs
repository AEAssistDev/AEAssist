using System.Text;
using AEAssist4.ReleaseTool.Core;
using COSXML;
using COSXML.Auth;
using COSXML.CosException;
using COSXML.Model.Bucket;
using COSXML.Model.Object;

namespace AEAssist4.ReleaseTool.Services;

// COS 发布器：按「版本内文件 → 版本清单 → 版本索引 → 删除过期版本/陈旧文件」顺序发布，
// 索引永远最后生效；每个版本目录都是全量文件。
public sealed class CosReleasePublisher
{
    private readonly string _bucket;
    private readonly string _region;
    private readonly string _prefix;
    private readonly CosXml _cos;

    public CosReleasePublisher(string bucket, string region, string prefix, string secretId, string secretKey)
    {
        _bucket = bucket;
        _region = region;
        _prefix = ReleaseObjectKeys.NormalizePrefix(prefix);
        var config = new CosXmlConfig.Builder().SetRegion(region).Build();
        var credentials = new DefaultQCloudCredentialProvider(secretId, secretKey, 7200);
        _cos = new CosXmlServer(config, credentials);
    }

    public string IndexKey => ReleaseObjectKeys.IndexKey(_prefix);

    public string IndexUrl => ReleaseObjectKeys.IndexUrl(_bucket, _region, _prefix);

    public string ManifestKey(string version) => ReleaseObjectKeys.ManifestKey(_prefix, version);

    public string FileKey(string version, string relativePath) => ReleaseObjectKeys.FileKey(_prefix, version, relativePath);

    public ReleaseVersionIndex? TryGetIndex(out string? error)
    {
        error = null;
        try
        {
            if (!_cos.DoesObjectExist(new DoesObjectExistRequest(_bucket, IndexKey)))
                return new ReleaseVersionIndex();

            var bytes = GetObjectBytes(IndexKey);
            return ReleaseVersionIndex.ReadFromJson(Encoding.UTF8.GetString(bytes));
        }
        catch (Exception ex) when (ex is CosClientException or CosServerException or InvalidDataException)
        {
            error = ex.Message;
            return null;
        }
    }

    public ReleaseManifest? TryGetRemoteManifest(string version, out string? error)
    {
        error = null;
        var key = ManifestKey(version);
        try
        {
            if (!_cos.DoesObjectExist(new DoesObjectExistRequest(_bucket, key)))
                return null;

            return ReleaseManifestJson.ReadFromJson(Encoding.UTF8.GetString(GetObjectBytes(key)));
        }
        catch (Exception ex) when (ex is CosClientException or CosServerException or InvalidDataException)
        {
            error = ex.Message;
            return null;
        }
    }

    public async Task PublishAsync(
        ReleaseManifest manifest,
        string localManifestPath,
        IReadOnlyList<ReleaseFileEntry> upload,
        IReadOnlyList<ReleaseFileEntry> delete,
        Func<string, string> resolveLocalPath,
        ReleaseVersionEntry versionEntry,
        ReleaseVersionIndex index,
        IReadOnlyList<ReleaseVersionEntry> expiredVersions,
        bool keepStale,
        IProgress<ReleaseProgress> progress,
        CancellationToken cancellationToken)
    {
        var version = versionEntry.Version;
        var totalBytes = upload.Sum(file => file.Size);
        var completed = 0;
        long sentBytes = 0;

        if (upload.Count > 0)
        {
            progress.Report(new ReleaseProgress("upload", $"Uploading {upload.Count} files to {version}", 0));
            await Parallel.ForEachAsync(
                upload,
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
                async (file, token) =>
                {
                    var localPath = resolveLocalPath(file.Path);
                    await Task.Run(() => UploadFileWithRetry(FileKey(version, file.Path), localPath, token), token)
                        .ConfigureAwait(false);
                    var done = Interlocked.Increment(ref completed);
                    var bytes = Interlocked.Add(ref sentBytes, file.Size);
                    var fraction = totalBytes > 0 ? (double)bytes / totalBytes : -1;
                    progress.Report(new ReleaseProgress("upload", $"{done}/{upload.Count} {file.Path}", fraction));
                }).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var manifestBytes = Encoding.UTF8.GetBytes(File.ReadAllText(localManifestPath));
        progress.Report(new ReleaseProgress("manifest", $"Uploading {version}/manifest.json"));
        UploadBytesWithRetry(ManifestKey(version), manifestBytes, "application/json", cancellationToken);

        // 先发布 trimmed 索引，再删过期目录；这样任何时刻 Loader 都不会看到“索引里有、目录已删”的版本。
        var indexBytes = Encoding.UTF8.GetBytes(index.Serialize());
        progress.Report(new ReleaseProgress("index", "Uploading versions.json"));
        UploadBytesWithRetry(IndexKey, indexBytes, "application/json", cancellationToken);

        var head = _cos.HeadObject(new HeadObjectRequest(_bucket, IndexKey));
        if (head.size != indexBytes.Length)
            throw new InvalidOperationException($"Index verification failed: remote size {head.size}, local {indexBytes.Length}.");

        foreach (var expired in expiredVersions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(new ReleaseProgress("retention", $"Deleting expired version {expired.Version}"));
            DeleteVersion(expired.Version, cancellationToken);
        }

        if (!keepStale && delete.Count > 0)
        {
            progress.Report(new ReleaseProgress("cleanup", $"Deleting {delete.Count} stale files in {version}", 0));
            for (var i = 0; i < delete.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var key = FileKey(version, delete[i].Path);
                try
                {
                    _cos.DeleteObject(new DeleteObjectRequest(_bucket, key));
                }
                catch (CosServerException ex)
                {
                    FileLog.Write($"Delete failed {key}: {ex.Message}");
                }

                progress.Report(new ReleaseProgress("cleanup", $"{i + 1}/{delete.Count} {delete[i].Path}", (double)(i + 1) / delete.Count));
            }
        }

        progress.Report(new ReleaseProgress("done", $"Published {version} ({manifest.Files.Count} files)", 1));
    }

    // 删除某个已发布版本目录，并从 versions.json 移除该版本；用于清理误发布或损坏的版本。
    public void DeletePublishedVersion(string version, CancellationToken cancellationToken)
    {
        if (!ReleaseSemanticVersion.TryParse(version, out var parsed))
            throw new InvalidDataException($"Invalid release version '{version}'.");

        var normalized = parsed.ToString();
        var index = TryGetIndex(out var error);
        if (index is null)
            throw new InvalidOperationException($"Failed to read versions.json: {error}");

        // 先更新索引再删对象：中途失败最多留下一个不再被索引引用的目录，不会让 Loader 看到缺文件版本。
        index.Versions.RemoveAll(entry => string.Equals(entry.Version, normalized, StringComparison.Ordinal));
        index.Normalize();
        var indexBytes = Encoding.UTF8.GetBytes(index.Serialize());
        UploadBytesWithRetry(IndexKey, indexBytes, "application/json", cancellationToken);
        var head = _cos.HeadObject(new HeadObjectRequest(_bucket, IndexKey));
        if (head.size != indexBytes.Length)
            throw new InvalidOperationException($"Index verification failed: remote size {head.size}, local {indexBytes.Length}.");

        DeleteVersion(normalized, cancellationToken);
    }

    private void DeleteVersion(string version, CancellationToken cancellationToken)
    {
        var prefix = ReleaseObjectKeys.VersionPrefix(_prefix, version);
        var keys = ListKeys(prefix, cancellationToken);
        if (keys.Count == 0)
            return;

        for (var offset = 0; offset < keys.Count; offset += 1000)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = keys.GetRange(offset, Math.Min(1000, keys.Count - offset));
            var request = new DeleteMultiObjectRequest(_bucket);
            request.SetObjectKeys(batch);
            _cos.DeleteMultiObjects(request);
        }
    }

    private List<string> ListKeys(string prefix, CancellationToken cancellationToken)
    {
        var keys = new List<string>();
        string? marker = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var request = new GetBucketRequest(_bucket);
            request.SetPrefix(prefix);
            request.SetMaxKeys("1000");
            if (marker is not null)
                request.SetMarker(marker);

            var result = _cos.GetBucket(request);
            foreach (var content in result.listBucket.contentsList)
                keys.Add(content.key);

            if (!result.listBucket.isTruncated || string.IsNullOrWhiteSpace(result.listBucket.nextMarker))
                break;

            marker = result.listBucket.nextMarker;
        }

        return keys;
    }

    private byte[] GetObjectBytes(string key)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AEAssist4.ReleaseTool", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var fileName = Guid.NewGuid().ToString("N");
        try
        {
            _cos.GetObject(new GetObjectRequest(_bucket, key, directory, fileName));
            return File.ReadAllBytes(Path.Combine(directory, fileName));
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                FileLog.Write($"Failed to remove temp object directory {directory}: {ex.Message}");
            }
        }
    }

    private void UploadFileWithRetry(string key, string localPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(localPath))
            throw new FileNotFoundException($"Local file missing for {key}", localPath);

        Exception? last = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var request = new PutObjectRequest(_bucket, key, localPath);
                var result = _cos.PutObject(request);
                if (result.IsSuccessful())
                    return;

                last = new InvalidOperationException($"COS put failed for {key}: {result.RawContentBodyString}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
            }

            if (attempt < 3)
                Thread.Sleep(TimeSpan.FromMilliseconds(500 * attempt));
        }

        throw new InvalidOperationException($"Upload failed for {key}: {last?.Message}", last);
    }

    private void UploadBytesWithRetry(string key, byte[] bytes, string contentType, CancellationToken cancellationToken)
    {
        Exception? last = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var request = new PutObjectRequest(_bucket, key, bytes);
                request.SetRequestHeader("Content-Type", contentType);
                var result = _cos.PutObject(request);
                if (result.IsSuccessful())
                    return;

                last = new InvalidOperationException($"COS put failed for {key}: {result.RawContentBodyString}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
            }

            if (attempt < 3)
                Thread.Sleep(TimeSpan.FromMilliseconds(500 * attempt));
        }

        throw new InvalidOperationException($"Upload failed for {key}: {last?.Message}", last);
    }
}
