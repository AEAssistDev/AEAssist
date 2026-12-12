using System;
using System.IO;
using System.Security.Cryptography;

namespace AEAssist4.Loader.Updater;

internal static class FileHashing
{
    private const int BufferSize = 128 * 1024;

    public static bool TryComputeSha256(string path, out long size, out string sha256)
    {
        size = 0;
        sha256 = string.Empty;

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return false;

            size = info.Length;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
            sha256 = Convert.ToHexStringLower(SHA256.HashData(stream));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static string ComputeSha256(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer, BufferSize);
        return Convert.ToHexStringLower(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
    }

    public static bool Matches(string path, long expectedSize, string expectedSha256)
    {
        if (!TryComputeSha256(path, out var size, out var actual))
            return false;

        return size == expectedSize && string.Equals(actual, expectedSha256, StringComparison.Ordinal);
    }

    public static bool TryReadStamp(string path, out LocalFileStamp stamp)
    {
        stamp = new LocalFileStamp();

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return false;

            // 只读元数据；调用方可先用 size+mtime 命中缓存，未命中再重新哈希。
            stamp.Size = info.Length;
            stamp.MtimeUtcTicks = info.LastWriteTimeUtc.Ticks;
            stamp.Sha256 = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
