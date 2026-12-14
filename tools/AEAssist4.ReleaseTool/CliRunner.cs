using System.Runtime.InteropServices;
using System.Text;
using AEAssist4.ReleaseTool.Core;
using AEAssist4.ReleaseTool.Services;

namespace AEAssist4.ReleaseTool;

// 无界面发布入口：便于 CI / 本地脚本复用同一套清单与差异逻辑。
internal static class CliRunner
{
    private const int AttachParentProcess = -1;
    private const int KeepVersions = 3;

    public static int Run(string[] args)
    {
        AttachConsole(AttachParentProcess);
        Console.OutputEncoding = Encoding.UTF8;

        Dictionary<string, string?> options;
        try
        {
            options = Parse(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        if (options.ContainsKey("help") || options.ContainsKey("h"))
        {
            PrintUsage();
            return 0;
        }

        var publish = options.ContainsKey("publish");
        var dryRun = options.ContainsKey("dry-run");
        var validateOnly = options.ContainsKey("validate-only");
        var deleteVersionArg = options.GetValueOrDefault("delete-version");
        var deleteVersion = !string.IsNullOrWhiteSpace(deleteVersionArg);
        if (deleteVersion && (publish || dryRun || validateOnly))
        {
            Console.Error.WriteLine("Use --delete-version by itself; it cannot be combined with --publish/--dry-run/--validate-only.");
            return 1;
        }

        if (!publish && !dryRun && !validateOnly && !deleteVersion)
        {
            PrintUsage();
            return 1;
        }

        try
        {
            var configPath = ToolPaths.ResolveConfigPath(options.GetValueOrDefault("config"));
            if (options.ContainsKey("config") && !File.Exists(configPath))
            {
                Console.Error.WriteLine($"Config file not found: {configPath}");
                return 1;
            }

            var config = ReleaseToolConfig.Load(configPath);
            if (deleteVersion)
                return DeletePublishedVersion(options, config, configPath, deleteVersionArg!);

            var sourceText = options.GetValueOrDefault("source") ?? config.Source;
            if (string.IsNullOrWhiteSpace(sourceText))
                sourceText = ToolPaths.DefaultOssDirectory();
            var acrText = options.GetValueOrDefault("acr") ?? config.Acr;
            if (string.IsNullOrWhiteSpace(acrText))
                acrText = ToolPaths.DefaultAcrDirectory();
            var versionFileText = options.GetValueOrDefault("version-file");
            if (string.IsNullOrWhiteSpace(versionFileText))
                versionFileText = ToolPaths.DefaultVersionFile();
            var versionFile = Path.GetFullPath(ToolPaths.ResolveInputPath(versionFileText));

            var source = Path.GetFullPath(ToolPaths.ResolveInputPath(sourceText));
            var acr = Path.GetFullPath(ToolPaths.ResolveInputPath(acrText));
            var version = ReleaseVersionFile.ReadVersion(versionFile);
            var bucket = options.GetValueOrDefault("bucket") ?? config.Bucket;
            var region = options.GetValueOrDefault("region") ?? config.Region;
            var prefix = options.GetValueOrDefault("prefix") ?? config.Prefix;
            var packagesArg = options.GetValueOrDefault("packages");
            IReadOnlyCollection<string>? packages = !string.IsNullOrWhiteSpace(packagesArg)
                ? packagesArg.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : config.Packages.Count > 0 ? config.Packages.ToArray() : null;
            var includePdb = options.ContainsKey("include-pdb") || config.IncludePdb;
            var keepStale = options.ContainsKey("keep-stale") || config.KeepStale;

            Console.WriteLine($"Config : {configPath}");
            Console.WriteLine($"Source : {source}");
            Console.WriteLine($"ACR    : {acr}");
            Console.WriteLine($"Version: {version} (next: {version.NextPatch()}, from {versionFile})");

            var result = ReleaseManifestBuilder.Build(
                new ReleaseBuildOptions
                {
                    OssDirectory = source,
                    AcrDirectory = acr,
                    SelectedAcrPackages = packages,
                    IncludePdb = includePdb,
                    ReleaseVersion = version.ToString(),
                    VerifyOssHashes = !options.ContainsKey("no-hash"),
                },
                progress: null,
                cancellationToken: CancellationToken.None);

            var manifestPath = Path.Combine(Path.GetDirectoryName(source.TrimEnd(Path.DirectorySeparatorChar))!, "ReleaseManifest.json");
            ReleaseManifestJson.Write(manifestPath, result.Manifest);
            Console.WriteLine($"Files  : {result.Manifest.Files.Count} ({result.AcrPackages.Count} ACR packages)");
            Console.WriteLine($"Manifest: {manifestPath}  releaseId={result.Manifest.ReleaseId}");
            foreach (var warning in result.Warnings)
                Console.WriteLine($"WARN   : {warning}");

            if (validateOnly)
            {
                Console.WriteLine($"Next   : {version.NextPatch()} (version file unchanged)");
                return 0;
            }

            var secretId = config.SecretId;
            var secretKey = config.SecretKey;
            if (string.IsNullOrWhiteSpace(secretId))
                secretId = Environment.GetEnvironmentVariable("TENCENTCLOUD_SECRET_ID") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(secretKey))
                secretKey = Environment.GetEnvironmentVariable("TENCENTCLOUD_SECRET_KEY") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(secretId) || string.IsNullOrWhiteSpace(secretKey))
            {
                Console.Error.WriteLine("Missing COS credentials: set secretId/secretKey in the config file or TENCENTCLOUD_SECRET_ID / TENCENTCLOUD_SECRET_KEY.");
                return 1;
            }

            var publisher = new CosReleasePublisher(bucket, region, prefix, secretId, secretKey);
            Console.WriteLine($"Index  : {publisher.IndexUrl}");
            var index = publisher.TryGetIndex(out var indexError);
            if (index is null)
            {
                Console.Error.WriteLine($"Failed to read versions.json: {indexError}");
                return 2;
            }

            var remote = publisher.TryGetRemoteManifest(version.ToString(), out var remoteError);
            if (remoteError is not null)
            {
                Console.Error.WriteLine($"Failed to read remote manifest: {remoteError}");
                return 2;
            }

            var publishedAcrPackages = packages
                ?? result.AcrPackages.Select(package => package.FolderName).ToArray();
            var plan = ReleaseDiff.Compute(
                result.Manifest,
                remote,
                new ReleaseDiffOptions
                {
                    KeepStale = keepStale,
                    SelectedAcrPackages = publishedAcrPackages,
                });

            Console.WriteLine($"Upload : {plan.Upload.Count} files, {plan.UploadBytes / 1024.0 / 1024.0:F2} MB");
            Console.WriteLine($"Delete : {plan.Delete.Count} files, {plan.DeleteBytes / 1024.0 / 1024.0:F2} MB");
            Console.WriteLine($"Skip   : {plan.Unchanged.Count} files{(plan.FirstPublish ? " (first publish of this version)" : string.Empty)}");
            Console.WriteLine($"Retain : latest {KeepVersions} versions");

            if (dryRun)
            {
                Console.WriteLine($"Next   : {version.NextPatch()} (version file unchanged)");
                return 0;
            }

            var entry = new ReleaseVersionEntry
            {
                Version = version.ToString(),
                ReleaseId = result.Manifest.ReleaseId ?? string.Empty,
                PublishedAtUtc = DateTimeOffset.UtcNow,
                FileCount = result.Manifest.Files.Count,
                TotalBytes = result.Manifest.Files.Sum(file => file.Size),
            };
            index.Upsert(entry);
            var expired = index.Trim(KeepVersions);

            var progress = new ConsoleProgress();
            publisher.PublishAsync(
                result.Manifest,
                manifestPath,
                plan.Upload,
                plan.Delete,
                path => path.StartsWith("ACR/", StringComparison.Ordinal)
                    ? Path.Combine(acr, path[4..].Replace('/', Path.DirectorySeparatorChar))
                    : Path.Combine(source, path.Replace('/', Path.DirectorySeparatorChar)),
                entry,
                index,
                expired,
                keepStale,
                progress,
                CancellationToken.None).GetAwaiter().GetResult();

            var nextVersion = version.NextPatch();
            ReleaseVersionFile.WriteVersion(versionFile, nextVersion);
            Console.WriteLine($"Published: {publisher.IndexUrl} ({version})");
            Console.WriteLine($"Version file: {versionFile} -> {nextVersion} (commit version.json to git)");
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled.");
            return 3;
        }
        catch (Exception ex)
        {
            FileLog.Write($"CLI failed: {ex}");
            Console.Error.WriteLine(ex);
            return 2;
        }
    }

    private static int DeletePublishedVersion(
        Dictionary<string, string?> options,
        ReleaseToolConfig config,
        string configPath,
        string version)
    {
        var bucket = options.GetValueOrDefault("bucket") ?? config.Bucket;
        var region = options.GetValueOrDefault("region") ?? config.Region;
        var prefix = options.GetValueOrDefault("prefix") ?? config.Prefix;
        var secretId = config.SecretId;
        var secretKey = config.SecretKey;
        if (string.IsNullOrWhiteSpace(secretId))
            secretId = Environment.GetEnvironmentVariable("TENCENTCLOUD_SECRET_ID") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(secretKey))
            secretKey = Environment.GetEnvironmentVariable("TENCENTCLOUD_SECRET_KEY") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(secretId) || string.IsNullOrWhiteSpace(secretKey))
        {
            Console.Error.WriteLine("Missing COS credentials: set secretId/secretKey in the config file or TENCENTCLOUD_SECRET_ID / TENCENTCLOUD_SECRET_KEY.");
            return 1;
        }

        var publisher = new CosReleasePublisher(bucket, region, prefix, secretId, secretKey);
        Console.WriteLine($"Config : {configPath}");
        Console.WriteLine($"Delete : {version} from {publisher.IndexUrl}");
        publisher.DeletePublishedVersion(version, CancellationToken.None);
        Console.WriteLine($"Deleted: {version} (also removed from versions.json)");
        return 0;
    }

    private static Dictionary<string, string?> Parse(string[] args)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"Unexpected argument: {arg}");

            var body = arg[2..];
            var equals = body.IndexOf('=');
            if (equals >= 0)
            {
                result[body[..equals]] = body[(equals + 1)..];
                continue;
            }

            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                result[body] = args[++i];
                continue;
            }

            result[body] = null;
        }

        return result;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            AEAssist4.ReleaseTool --validate-only | --dry-run | --publish | --delete-version <ver> [options]

              --config <file>       Config file (default: config/local/release.json)
              --delete-version <v>  Delete <prefix>/<v>/ and remove <v> from versions.json
              --source <dir>        OssRelease directory (default: config source, then Output/Release/OssRelease)
              --acr <dir>           ACR directory (default: config acr, then Output/Release/ACR)
              --version-file <file> Version file (default: version.json at repo root)
              --packages a,b        ACR package folder names (default: config packages, then all)
              --include-pdb         Include .pdb files in the manifest
              --keep-stale          Do not delete stale files inside the version directory
              --no-hash             Skip OSS SHA-256 verification
              --bucket/--region/--prefix
                                    COS target (default: config values, then aeassist-4-1257185819 / ap-hongkong / AEAssist4/Release)

            Publishing uploads to <prefix>/<version>/..., writes versions.json, and keeps the latest 3 versions.
            Credentials: config secretId/secretKey, falling back to TENCENTCLOUD_SECRET_ID / TENCENTCLOUD_SECRET_KEY.
            Config path can also be set with AEASSIST4_RELEASE_CONFIG.
            """);
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    private sealed class ConsoleProgress : IProgress<ReleaseProgress>
    {
        public void Report(ReleaseProgress value)
        {
            if (value.Fraction >= 0)
                Console.WriteLine($"[{value.Stage}] {value.Message} ({value.Fraction:P0})");
            else
                Console.WriteLine($"[{value.Stage}] {value.Message}");
        }
    }
}
