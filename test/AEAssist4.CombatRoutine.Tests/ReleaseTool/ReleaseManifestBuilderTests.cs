using AEAssist4.ReleaseTool.Core;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.ReleaseTool;

// 发布清单构建：OSS 条目复用、ACR 包过滤、路径/哈希校验与 releaseId 稳定性。
public sealed class ReleaseManifestBuilderTests
{
    [Fact]
    public void BuildsManifestFromOssAndSelectedAcrPackages()
    {
        using var temp = new TemporaryDirectory();
        var oss = CreateOss(temp.Path,
            ("Core/a.dll", "aaa"),
            ("Resources/b.png", "bbbb"));
        var acr = Path.Combine(temp.Path, "ACR");
        WriteAcrPackage(acr, "BardAI", ("BardAI.dll", "bard"), ("timeline-api.json", "{}"), ("BardAI.pdb", "pdb"));
        WriteAcrPackage(acr, "MachinistAI", ("MachinistAI.dll", "mch"));

        var result = ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = acr,
            SelectedAcrPackages = ["BardAI"],
            ReleaseVersion = "1.0.0",
            VerifyOssHashes = true,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            new[] { "ACR/BardAI/BardAI.dll", "ACR/BardAI/timeline-api.json", "Core/a.dll", "Resources/b.png" },
            result.Manifest.Files.Select(f => f.Path));
        Assert.Equal("acr", result.Manifest.Files[0].Module);
        Assert.Equal("2026.1.1", result.Manifest.Version);
        Assert.Equal(16, result.Manifest.ReleaseId!.Length);
        var package = Assert.Single(result.AcrPackages);
        Assert.Equal("BardAI", package.FolderName);
        Assert.Equal(2, package.FileCount);
    }

    [Fact]
    public void SkipsExternalRepositoryManagedPackage()
    {
        using var temp = new TemporaryDirectory();
        var oss = CreateOss(temp.Path, ("Core/a.dll", "aaa"));
        var acr = Path.Combine(temp.Path, "ACR");
        WriteAcrPackage(acr, "BardAI", ("BardAI.dll", "bard"), (".acr-source.json", "{}"));

        var result = ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = acr,
            ReleaseVersion = "1.0.0",
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Single(result.Manifest.Files);
        Assert.Contains(result.Warnings, w => w.Contains(".acr-source.json", StringComparison.Ordinal));
    }

    [Fact]
    public void RejectsAcrPackageContainingHostAssembly()
    {
        using var temp = new TemporaryDirectory();
        var oss = CreateOss(temp.Path, ("Core/a.dll", "aaa"));
        var acr = Path.Combine(temp.Path, "ACR");
        WriteAcrPackage(acr, "BardAI", ("BardAI.dll", "bard"), ("AEAssist4.Jobs.dll", "host"));

        var ex = Assert.Throws<InvalidDataException>(() => ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = acr,
            ReleaseVersion = "1.0.0",
        }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("host assembly", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RejectsHashMismatchInOssManifest()
    {
        using var temp = new TemporaryDirectory();
        var oss = CreateOss(temp.Path, ("Core/a.dll", "aaa"));
        var manifestPath = Path.Combine(oss, "manifest.json");
        var manifest = ReleaseManifestJson.Read(manifestPath);
        manifest.Files[0] = new ReleaseFileEntry
        {
            Path = manifest.Files[0].Path,
            Module = manifest.Files[0].Module,
            Size = manifest.Files[0].Size,
            Sha256 = new string('0', 64),
        };
        ReleaseManifestJson.Write(manifestPath, manifest);

        var ex = Assert.Throws<InvalidDataException>(() => ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = Path.Combine(temp.Path, "ACR"),
            ReleaseVersion = "1.0.0",
            VerifyOssHashes = true,
        }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("sha256 mismatch", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RejectsPathTraversalInOssManifest()
    {
        using var temp = new TemporaryDirectory();
        var oss = CreateOss(temp.Path, ("Core/a.dll", "aaa"));
        var manifestPath = Path.Combine(oss, "manifest.json");
        var manifest = ReleaseManifestJson.Read(manifestPath);
        manifest.Files[0] = new ReleaseFileEntry
        {
            Path = "Core/../evil.dll",
            Module = "core",
            Size = 3,
            Sha256 = new string('0', 64),
        };
        ReleaseManifestJson.Write(manifestPath, manifest);

        Assert.Throws<InvalidDataException>(() => ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = Path.Combine(temp.Path, "ACR"),
            ReleaseVersion = "1.0.0",
            VerifyOssHashes = false,
        }, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ReleaseIdIgnoresInputOrder()
    {
        var a = new ReleaseFileEntry { Path = "Core/a.dll", Module = "core", Size = 1, Sha256 = "aa" };
        var b = new ReleaseFileEntry { Path = "Resources/b.png", Module = "resources", Size = 2, Sha256 = "bb" };

        Assert.Equal(ReleaseId.Compute([a, b]), ReleaseId.Compute([b, a]));
    }

    [Fact]
    public void CarriesOptionalModulesThroughFromOssManifest()
    {
        using var temp = new TemporaryDirectory();
        var oss = CreateOss(temp.Path, ("Core/a.dll", "aaa"));
        var manifestPath = Path.Combine(oss, "manifest.json");
        var ossManifest = ReleaseManifestJson.Read(manifestPath);
        ossManifest.OptionalModules =
        [
            new ReleaseOptionalModule
            {
                Id = "timelines",
                DisplayKey = "updater.optional.timelines",
                DefaultSelected = true,
                FileCount = 118,
                SizeBytes = 4321,
            },
        ];
        ReleaseManifestJson.Write(manifestPath, ossManifest);

        var result = ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = Path.Combine(temp.Path, "ACR"),
            ReleaseVersion = "1.0.0",
        }, cancellationToken: TestContext.Current.CancellationToken);

        var module = Assert.Single(result.Manifest.OptionalModules);
        Assert.Equal("timelines", module.Id);
        Assert.True(module.DefaultSelected);
        Assert.Equal(4321, module.SizeBytes);
    }

    [Fact]
    public void CarriesAndVerifiesLoaderPackageFromOssManifest()
    {
        using var temp = new TemporaryDirectory();
        var oss = CreateOss(temp.Path, ("Core/a.dll", "aaa"));
        var loaderFiles = new[]
        {
            ("Loader/AEAssist4.Loader.dll", "loader-dll"),
            ("Loader/AEAssist4.Loader.json", "{}"),
            ("Loader/images/icon.png", "png"),
        };

        var loaderEntries = new List<ReleaseFileEntry>();
        foreach (var (relative, content) in loaderFiles)
        {
            var full = Path.Combine(oss, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
            var info = new FileInfo(full);
            loaderEntries.Add(new ReleaseFileEntry
            {
                Path = relative,
                Module = "loader",
                Size = info.Length,
                Sha256 = FileHasher.Sha256Hex(full, TestContext.Current.CancellationToken),
            });
        }

        var manifestPath = Path.Combine(oss, "manifest.json");
        var ossManifest = ReleaseManifestJson.Read(manifestPath);
        ossManifest.Loader = new ReleaseLoaderPackage
        {
            Version = "1.0.5",
            Files = loaderEntries,
        };
        ReleaseManifestJson.Write(manifestPath, ossManifest);

        var result = ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = Path.Combine(temp.Path, "ACR"),
            ReleaseVersion = "1.0.6",
            VerifyOssHashes = true,
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(result.Manifest.Loader);
        Assert.Equal("1.0.6", result.Manifest.Loader.Version);
        Assert.Equal(3, result.Manifest.Loader.Files.Count);
        Assert.DoesNotContain(result.Manifest.Files, f => f.Path.StartsWith("Loader/", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RejectsLoaderPackageWithDisallowedPathOrMissingEntryDll()
    {
        using var temp = new TemporaryDirectory();
        var oss = CreateOss(temp.Path, ("Core/a.dll", "aaa"));
        var jsonPath = Path.Combine(oss, "Loader", "AEAssist4.Loader.json");
        Directory.CreateDirectory(Path.GetDirectoryName(jsonPath)!);
        File.WriteAllText(jsonPath, "{}");

        var manifestPath = Path.Combine(oss, "manifest.json");
        var ossManifest = ReleaseManifestJson.Read(manifestPath);
        ossManifest.Loader = new ReleaseLoaderPackage
        {
            Version = "1.0.5",
            Files =
            [
                new ReleaseFileEntry
                {
                    Path = "Loader/AEAssist4.Loader.json",
                    Module = "loader",
                    Size = new FileInfo(jsonPath).Length,
                    Sha256 = FileHasher.Sha256Hex(jsonPath, TestContext.Current.CancellationToken),
                },
            ],
        };
        ReleaseManifestJson.Write(manifestPath, ossManifest);

        var ex = Assert.Throws<InvalidDataException>(() => ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = Path.Combine(temp.Path, "ACR"),
            ReleaseVersion = "1.0.6",
        }, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains("AEAssist4.Loader.dll", ex.Message);

        ossManifest.Loader.Files.Add(new ReleaseFileEntry
        {
            Path = "Loader/evil.exe",
            Module = "loader",
            Size = 1,
            Sha256 = new string('a', 64),
        });
        ReleaseManifestJson.Write(manifestPath, ossManifest);

        Assert.Throws<InvalidDataException>(() => ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = Path.Combine(temp.Path, "ACR"),
            ReleaseVersion = "1.0.6",
        }, cancellationToken: TestContext.Current.CancellationToken));

        // Loader/images/evil.exe 应被拒绝。
        var evilPath = Path.Combine(oss, "Loader", "images", "evil.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(evilPath)!);
        File.WriteAllText(evilPath, "evil");
        var dllPath = Path.Combine(oss, "Loader", "AEAssist4.Loader.dll");
        File.WriteAllText(dllPath, "dll");
        ossManifest.Loader.Files =
        [
            new ReleaseFileEntry
            {
                Path = "Loader/AEAssist4.Loader.dll",
                Module = "loader",
                Size = new FileInfo(dllPath).Length,
                Sha256 = FileHasher.Sha256Hex(dllPath, TestContext.Current.CancellationToken),
            },
            new ReleaseFileEntry
            {
                Path = "Loader/images/evil.exe",
                Module = "loader",
                Size = new FileInfo(evilPath).Length,
                Sha256 = FileHasher.Sha256Hex(evilPath, TestContext.Current.CancellationToken),
            },
        ];
        ReleaseManifestJson.Write(manifestPath, ossManifest);

        Assert.Throws<InvalidDataException>(() => ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = Path.Combine(temp.Path, "ACR"),
            ReleaseVersion = "1.0.6",
        }, cancellationToken: TestContext.Current.CancellationToken));

        // 大小写重复路径应被拒绝。
        var iconPath = Path.Combine(oss, "Loader", "images", "icon.png");
        File.WriteAllText(iconPath, "png");
        ossManifest.Loader.Files =
        [
            new ReleaseFileEntry
            {
                Path = "Loader/AEAssist4.Loader.dll",
                Module = "loader",
                Size = new FileInfo(dllPath).Length,
                Sha256 = FileHasher.Sha256Hex(dllPath, TestContext.Current.CancellationToken),
            },
            new ReleaseFileEntry
            {
                Path = "Loader/images/icon.png",
                Module = "loader",
                Size = new FileInfo(iconPath).Length,
                Sha256 = FileHasher.Sha256Hex(iconPath, TestContext.Current.CancellationToken),
            },
            new ReleaseFileEntry
            {
                Path = "Loader/images/ICON.png",
                Module = "loader",
                Size = new FileInfo(iconPath).Length,
                Sha256 = FileHasher.Sha256Hex(iconPath, TestContext.Current.CancellationToken),
            },
        ];
        ReleaseManifestJson.Write(manifestPath, ossManifest);

        var dupEx = Assert.Throws<InvalidDataException>(() => ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = Path.Combine(temp.Path, "ACR"),
            ReleaseVersion = "1.0.6",
        }, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains("duplicate", dupEx.Message, StringComparison.OrdinalIgnoreCase);

        // 非 3 段版本号在包含 loader 时应被拒绝。
        ossManifest.Loader.Files = [ossManifest.Loader.Files[0]];
        ReleaseManifestJson.Write(manifestPath, ossManifest);
        Assert.Throws<InvalidDataException>(() => ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = Path.Combine(temp.Path, "ACR"),
            ReleaseVersion = "1.0.6-rc1",
        }, cancellationToken: TestContext.Current.CancellationToken));

        // ossManifest.Loader.Files 为空应抛 InvalidDataException。
        ossManifest.Loader.Files = [];
        ReleaseManifestJson.Write(manifestPath, ossManifest);
        var emptyEx = Assert.Throws<InvalidDataException>(() => ReleaseManifestBuilder.Build(new ReleaseBuildOptions
        {
            OssDirectory = oss,
            AcrDirectory = Path.Combine(temp.Path, "ACR"),
            ReleaseVersion = "1.0.6",
        }, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("OSS manifest.json loader package contains no files.", emptyEx.Message);
    }

    [Fact]
    public void ReleasePathRulesRejectsReservedDeviceNameWithExtensionAndNonImageLoaderFiles()
    {
        Assert.NotNull(ReleasePathRules.ValidateBundlePath("Core/CON.txt", "core"));
        Assert.NotNull(ReleasePathRules.ValidateLoaderPath("Loader/images/evil.exe"));
        Assert.Null(ReleasePathRules.ValidateLoaderPath("Loader/images/icon.png"));
    }

    internal static string CreateOss(string root, params (string Path, string Content)[] files)
    {
        var oss = Path.Combine(root, "OssRelease");
        Directory.CreateDirectory(oss);
        var entries = new List<ReleaseFileEntry>();
        foreach (var (relative, content) in files)
        {
            var full = Path.Combine(oss, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
            var info = new FileInfo(full);
            entries.Add(new ReleaseFileEntry
            {
                Path = relative,
                Module = ReleasePathRules.InferModule(relative)!,
                Size = info.Length,
                Sha256 = FileHasher.Sha256Hex(full, TestContext.Current.CancellationToken),
            });
        }

        ReleaseManifestJson.Write(Path.Combine(oss, "manifest.json"), new ReleaseManifest
        {
            SchemaVersion = 1,
            Version = "2026.1.1",
            ContractVersion = 2,
            MinLoaderVersion = "0.0.0.1",
            RuntimeIgnoredPaths = ["Log/", "Timelines/", "OnlineData/", "CombatRoutine/", "ACR/"],
            Files = entries,
        });
        return oss;
    }

    internal static void WriteAcrPackage(string acrRoot, string name, params (string Path, string Content)[] files)
    {
        var packageDir = Path.Combine(acrRoot, name);
        Directory.CreateDirectory(packageDir);
        foreach (var (relative, content) in files)
        {
            var full = Path.Combine(packageDir, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
    }
}
