using System.Text.RegularExpressions;

namespace AEAssist4.ReleaseTool.Core;

// 从 OSS staging + 已构建 ACR 目录生成自动更新清单；校验路径、哈希与 ACR 包结构。
public static partial class ReleaseManifestBuilder
{
    private static readonly string[] AllowedAcrExtensions = [".dll", ".json"];

    public static ReleaseBuildResult Build(
        ReleaseBuildOptions options,
        IProgress<ReleaseBuildProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!ReleaseVersionRegex().IsMatch(options.ReleaseVersion))
            throw new InvalidDataException($"release version '{options.ReleaseVersion}' must match [0-9A-Za-z._-]{{1,64}}.");

        var ossDirectory = Path.GetFullPath(options.OssDirectory);
        var ossManifestPath = Path.Combine(ossDirectory, "manifest.json");
        if (!Directory.Exists(ossDirectory))
            throw new DirectoryNotFoundException($"OSS release directory not found: {ossDirectory}");
        if (!File.Exists(ossManifestPath))
            throw new FileNotFoundException("OSS release manifest.json not found.", ossManifestPath);

        var ossManifest = ReleaseManifestJson.Read(ossManifestPath);
        if (ossManifest.SchemaVersion != 1)
            throw new InvalidDataException($"unsupported OSS manifest schemaVersion {ossManifest.SchemaVersion}.");
        if (ossManifest.Files.Count == 0)
            throw new InvalidDataException("OSS manifest.json contains no files.");

        var warnings = new List<string>();
        var acrFiles = EnumerateAcrFiles(options, warnings, cancellationToken);
        var total = ossManifest.Files.Count + acrFiles.Count;
        var completed = 0;

        var files = new List<ReleaseFileEntry>(total);
        foreach (var entry in ossManifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var error = ReleasePathRules.ValidateBundlePath(entry.Path, entry.Module);
            if (error is not null)
                throw new InvalidDataException(error);

            var fullPath = Path.Combine(ossDirectory, entry.Path.Replace('/', Path.DirectorySeparatorChar));
            var info = new FileInfo(fullPath);
            if (!info.Exists)
                throw new FileNotFoundException($"manifest entry is missing on disk: {entry.Path}", fullPath);
            if (info.Length != entry.Size)
                throw new InvalidDataException($"size mismatch for '{entry.Path}': manifest={entry.Size}, disk={info.Length}.");

            var sha256 = entry.Sha256;
            if (options.VerifyOssHashes)
            {
                sha256 = FileHasher.Sha256Hex(fullPath, cancellationToken);
                if (!string.Equals(sha256, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"sha256 mismatch for '{entry.Path}'.");
            }

            files.Add(new ReleaseFileEntry { Path = entry.Path, Module = entry.Module, Size = info.Length, Sha256 = sha256 });
            progress?.Report(new ReleaseBuildProgress(++completed, total, entry.Path));
        }

        foreach (var acr in acrFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sha256 = FileHasher.Sha256Hex(acr.FullPath, cancellationToken);
            files.Add(new ReleaseFileEntry { Path = acr.BundlePath, Module = "acr", Size = acr.Size, Sha256 = sha256 });
            progress?.Report(new ReleaseBuildProgress(++completed, total, acr.BundlePath));
        }

        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        var duplicate = files
            .GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new InvalidDataException($"duplicate manifest path '{duplicate.Key}'.");

        var manifest = new ReleaseManifest
        {
            SchemaVersion = 1,
            Version = ossManifest.Version,
            ContractVersion = ossManifest.ContractVersion,
            MinLoaderVersion = ossManifest.MinLoaderVersion,
            RuntimeIgnoredPaths = ossManifest.RuntimeIgnoredPaths,
            OptionalModules = ossManifest.OptionalModules,
            ReleaseVersion = options.ReleaseVersion,
            ReleaseId = ReleaseId.Compute(files),
            Files = files,
        };

        return new ReleaseBuildResult
        {
            Manifest = manifest,
            Warnings = warnings,
            AcrPackages = acrFiles
                .GroupBy(f => f.PackageName, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new AcrPackageInfo
                {
                    FolderName = g.Key,
                    FileCount = g.Count(),
                    TotalBytes = g.Sum(f => f.Size),
                })
                .ToList(),
        };
    }

    private static List<AcrFile> EnumerateAcrFiles(
        ReleaseBuildOptions options,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var result = new List<AcrFile>();
        var acrDirectory = Path.GetFullPath(options.AcrDirectory);
        if (!Directory.Exists(acrDirectory))
        {
            warnings.Add($"ACR directory not found, publishing without ACR: {acrDirectory}");
            return result;
        }

        var selected = options.SelectedAcrPackages is { Count: > 0 }
            ? new HashSet<string>(options.SelectedAcrPackages, StringComparer.OrdinalIgnoreCase)
            : null;

        foreach (var packageDirectory in Directory.EnumerateDirectories(acrDirectory).OrderBy(d => d, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var packageName = Path.GetFileName(packageDirectory);
            if (selected is not null && !selected.Contains(packageName))
                continue;
            if (selected is null && !File.Exists(Path.Combine(packageDirectory, packageName + ".dll")))
                continue;

            var error = ReleasePathRules.ValidateBundlePath($"ACR/{packageName}/x.dll");
            if (error is not null)
            {
                warnings.Add($"skipped ACR package '{packageName}': {error}");
                continue;
            }

            if (File.Exists(Path.Combine(packageDirectory, ".acr-source.json")))
            {
                warnings.Add($"skipped ACR package '{packageName}': managed by the in-game repository (.acr-source.json).");
                continue;
            }

            var entryDll = Path.Combine(packageDirectory, packageName + ".dll");
            if (!File.Exists(entryDll))
            {
                warnings.Add($"skipped ACR package '{packageName}': entry assembly '{packageName}.dll' is missing.");
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(packageDirectory, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(packageDirectory, file).Replace('\\', '/');
                var fileName = Path.GetFileName(file);

                if (fileName.Equals(".acr-source.json", StringComparison.OrdinalIgnoreCase))
                    continue;

                var extension = Path.GetExtension(file);
                if (!AllowedAcrExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                    continue;
                if (!options.IncludePdb && extension.Equals(".pdb", StringComparison.OrdinalIgnoreCase))
                    continue;

                var acrError = ReleasePathRules.ValidateAcrFile(relative);
                if (acrError is not null)
                    throw new InvalidDataException($"ACR package '{packageName}' file '{relative}': {acrError}");

                var bundlePath = $"ACR/{packageName}/{relative}";
                var bundleError = ReleasePathRules.ValidateBundlePath(bundlePath, "acr");
                if (bundleError is not null)
                    throw new InvalidDataException(bundleError);

                result.Add(new AcrFile(
                    packageName,
                    bundlePath,
                    file,
                    new FileInfo(file).Length));
            }
        }

        return result;
    }

    [GeneratedRegex("^[0-9A-Za-z._-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseVersionRegex();

    private readonly record struct AcrFile(string PackageName, string BundlePath, string FullPath, long Size);
}
