namespace AEAssist4.ReleaseTool.Core;

// COS 键规则：`<prefix>/<version>/...` 放某一版全量文件，`<prefix>/versions.json` 是版本目录。
public static class ReleaseObjectKeys
{
    public const string IndexFileName = "versions.json";

    public const string ManifestFileName = "manifest.json";

    public static string NormalizePrefix(string prefix)
        => string.IsNullOrWhiteSpace(prefix) ? string.Empty : prefix.Trim().Trim('/') + "/";

    public static string IndexKey(string prefix) => NormalizePrefix(prefix) + IndexFileName;

    public static string VersionPrefix(string prefix, string version)
    {
        var parsed = ReleaseSemanticVersion.Parse(version);
        return NormalizePrefix(prefix) + parsed + "/";
    }

    public static string ManifestKey(string prefix, string version)
        => VersionPrefix(prefix, version) + ManifestFileName;

    public static string FileKey(string prefix, string version, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        return VersionPrefix(prefix, version) + relativePath.TrimStart('/');
    }

    public static string IndexUrl(string bucket, string region, string prefix)
        => $"https://{bucket}.cos.{region}.myqcloud.com/{IndexKey(prefix)}";

    public static string VersionManifestUrl(string bucket, string region, string prefix, string version)
        => $"https://{bucket}.cos.{region}.myqcloud.com/{ManifestKey(prefix, version)}";
}
