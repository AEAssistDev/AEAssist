namespace AEAssist4.ReleaseTool.Core;

// COS 键规则：`<prefix>/<version>/...` 放某一版全量文件，`<prefix>/modules/<id>/<version>/...` 放独立可选包，`<prefix>/versions.json` 是版本目录。
public static class ReleaseObjectKeys
{
    public const string IndexFileName = "versions.json";

    public const string ManifestFileName = "manifest.json";

    public const string ModulesFolderName = "modules";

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

    public static string ModuleRootPrefix(string prefix, string moduleId)
    {
        if (!ReleaseModuleCatalog.IsValidModuleId(moduleId))
            throw new InvalidDataException($"Invalid optional module id '{moduleId}'.");

        return $"{NormalizePrefix(prefix)}{ModulesFolderName}/{moduleId}/";
    }

    public static string ModuleVersionPrefix(string prefix, string moduleId, string version)
    {
        var parsed = ReleaseSemanticVersion.Parse(version);
        return ModuleRootPrefix(prefix, moduleId) + parsed + "/";
    }

    public static string ModuleManifestKey(string prefix, string moduleId, string version)
        => ModuleVersionPrefix(prefix, moduleId, version) + ManifestFileName;

    public static string ModuleFileKey(string prefix, string moduleId, string version, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        return ModuleVersionPrefix(prefix, moduleId, version) + relativePath.TrimStart('/');
    }

    public static string IndexUrl(string bucket, string region, string prefix)
        => $"https://{bucket}.cos.{region}.myqcloud.com/{IndexKey(prefix)}";
}
