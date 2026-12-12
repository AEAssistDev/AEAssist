using System.Security.Cryptography;
using System.Text;

namespace AEAssist4.ReleaseTool.Core;

// 发布标识：由排序后的 path + sha256 派生，保证同一内容得到同一 releaseId。
public static class ReleaseId
{
    public static string Compute(IEnumerable<ReleaseFileEntry> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in files.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(file.Path));
            hash.AppendData([0]);
            hash.AppendData(Encoding.UTF8.GetBytes(file.Sha256));
            hash.AppendData([(byte)'\n']);
        }

        return Convert.ToHexString(hash.GetHashAndReset())[..16].ToLowerInvariant();
    }
}
