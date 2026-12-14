using System.Text;
using AEAssist4.Loader.Updater;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Loader;

// 清单解析/校验：路径、module、大小与哈希的准入规则。
public sealed class UpdateManifestTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public void ParsesCoreResourcesTimelineSkillsAndAcrEntriesAndAllowsCoreEntryAssembly()
    {
        var json = $$"""
        {
          "schemaVersion": 1,
          "contractVersion": 2,
          "minLoaderVersion": "0.0.0.1",
          "releaseVersion": "2026.12.12.1425",
          "files": [
            { "path": "Core/AEAssist4.dll", "module": "core", "size": 10, "sha256": "{{Sha}}" },
            { "path": "Core/Resources/a.png", "module": "core", "size": 20, "sha256": "{{Sha}}" },
            { "path": "Resources/b.png", "module": "resources", "size": 30, "sha256": "{{Sha}}" },
            { "path": "TimelineSkills/cli/a.dll", "module": "timeline-skills", "size": 40, "sha256": "{{Sha}}" },
            { "path": "ACR/BardAI/BardAI.dll", "module": "acr", "size": 50, "sha256": "{{Sha}}" }
          ]
        }
        """;

        var ok = UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(json), out var manifest, out var error);

        Assert.True(ok, error);
        Assert.NotNull(manifest);
        Assert.Equal("2026.12.12.1425", manifest.ReleaseVersion);
        Assert.Equal(5, manifest.Files.Count);
    }

    [Fact]
    public void AcceptsOfficialBaselineTimelineEntries()
    {
        var ok = UpdateManifestParser.TryParse(
            BuildManifest("Timelines/_baseline/jobs/savage/war/m9s.job.json", "timelines"),
            out var manifest,
            out var error);

        Assert.True(ok, error);
        Assert.Equal("timelines", manifest!.Files[0].Module);
    }

    [Theory]
    [InlineData("Timelines/thirdparty/jobs/savage/war/m9s.job.json")]
    [InlineData("Timelines/_baseline")]
    [InlineData("Timelines/_baseline/")]
    public void RejectsTimelinePathsOutsideTheOfficialBaselineRepository(string path)
    {
        // 第三方仓库目录不归 Loader 管理：清单只能写 Timelines/_baseline/ 下的文件。
        var ok = UpdateManifestParser.TryParse(BuildManifest(path, "timelines"), out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    [Fact]
    public void AcceptsLegacyOssManifestWithoutModuleField()
    {
        // 旧版 OSS 打包清单只有 path/size/sha256；Loader 必须按路径推断 module。
        var json = $$"""
        {
          "schemaVersion": 1,
          "contractVersion": 2,
          "files": [
            { "path": "Core/AEAssist4.dll", "size": 10, "sha256": "{{Sha}}" }
          ]
        }
        """;

        var ok = UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(json), out var manifest, out var error);

        Assert.True(ok, error);
        Assert.NotNull(manifest);
        Assert.Null(manifest.Files[0].Module);
    }

    [Theory]
    [InlineData("ACR/BardAI/AEAssist4.dll")]
    [InlineData("ACR/BardAI/AEAssist4.CombatRoutine.Contracts.dll")]
    [InlineData("ACR/BardAI/Dalamud.dll")]
    [InlineData("ACR/BardAI/Lumina.Excel.dll")]
    public void RejectsAcrPackagesCarryingHostAssemblies(string path)
    {
        var ok = UpdateManifestParser.TryParse(BuildManifest(path, "acr"), out _, out var error);

        Assert.False(ok);
        Assert.Contains("must not be updated", error);
    }

    [Fact]
    public void RejectsLoaderAssemblyAnywhere()
    {
        var ok = UpdateManifestParser.TryParse(BuildManifest("Core/AEAssist4.Loader.dll", "core"), out _, out var error);

        Assert.False(ok);
        Assert.Contains("must not be updated", error);
    }

    [Theory]
    [InlineData("Core/../escape.dll")]
    [InlineData("/Core/a.dll")]
    [InlineData("Core\\a.dll")]
    [InlineData("Core//a.dll")]
    [InlineData("Core/.")]
    [InlineData("Other/a.dll")]
    public void RejectsUnsafeOrUnmanagedPaths(string path)
    {
        var module = path.StartsWith("Other/", StringComparison.Ordinal) ? "other" : "core";
        var ok = UpdateManifestParser.TryParse(BuildManifest(path, module), out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    [Fact]
    public void RejectsNonAsciiPath()
    {
        var path = "Core/" + char.ConvertFromUtf32(0x8D44) + ".dll";
        var ok = UpdateManifestParser.TryParse(BuildManifest(path, "core"), out _, out var error);

        Assert.False(ok);
        Assert.Contains("ASCII", error);
    }

    [Fact]
    public void RejectsDuplicatePaths()
    {
        var json = $$"""
        {
          "schemaVersion": 1,
          "files": [
            { "path": "Core/a.dll", "module": "core", "size": 1, "sha256": "{{Sha}}" },
            { "path": "Core/A.dll", "module": "core", "size": 1, "sha256": "{{Sha}}" }
          ]
        }
        """;

        var ok = UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(json), out _, out var error);

        Assert.False(ok);
        Assert.Contains("Duplicate", error);
    }

    [Theory]
    [InlineData("Core/a.dll", "resources")]
    [InlineData("Resources/a.dll", "core")]
    [InlineData("ACR/BardAI/a.dll", "core")]
    public void RejectsModuleThatDoesNotMatchPathPrefix(string path, string module)
    {
        var ok = UpdateManifestParser.TryParse(BuildManifest(path, module), out _, out var error);

        Assert.False(ok);
        Assert.Contains("declares module", error);
    }

    [Fact]
    public void RejectsUnsupportedSchemaVersion()
    {
        var json = $$"""
        {
          "schemaVersion": 2,
          "files": [
            { "path": "Core/a.dll", "module": "core", "size": 1, "sha256": "{{Sha}}" }
          ]
        }
        """;

        var ok = UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(json), out _, out var error);

        Assert.False(ok);
        Assert.Contains("schemaVersion", error);
    }

    [Fact]
    public void RejectsInvalidShaAndSize()
    {
        var json = """
        {
          "schemaVersion": 1,
          "files": [
            { "path": "Core/a.dll", "module": "core", "size": 1, "sha256": "abc" }
          ]
        }
        """;

        Assert.False(UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(json), out _, out var shaError));
        Assert.Contains("sha256", shaError);

        var negative = $$"""
        {
          "schemaVersion": 1,
          "files": [
            { "path": "Core/a.dll", "module": "core", "size": -1, "sha256": "{{Sha}}" }
          ]
        }
        """;

        Assert.False(UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(negative), out _, out var sizeError));
        Assert.Contains("size", sizeError);
    }

    [Fact]
    public void ValidatesReleaseVersionCharacters()
    {
        Assert.Null(UpdateManifestParser.ValidateReleaseVersion("2026.12.12_1425-rc1"));
        Assert.NotNull(UpdateManifestParser.ValidateReleaseVersion("2026/12/12"));
        Assert.NotNull(UpdateManifestParser.ValidateReleaseVersion(new string('a', 65)));
    }

    [Fact]
    public void ParsesOptionalModules()
    {
        var json = $$"""
        {
          "schemaVersion": 1,
          "optionalModules": [
            { "id": "timelines", "displayKey": "updater.optional.timelines", "defaultSelected": true, "sizeBytes": 4321, "fileCount": 1 },
            { "id": "timeline-skills", "displayKey": "updater.optional.timelineSkills", "defaultSelected": false, "sizeBytes": 100, "fileCount": 1 }
          ],
          "files": [
            { "path": "Timelines/_baseline/jobs/savage/war/m9s.job.json", "module": "timelines", "size": 1, "sha256": "{{Sha}}" },
            { "path": "TimelineSkills/cli/a.dll", "module": "timeline-skills", "size": 1, "sha256": "{{Sha}}" }
          ]
        }
        """;

        var ok = UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(json), out var manifest, out var error);

        Assert.True(ok, error);
        Assert.NotNull(manifest!.OptionalModules);
        Assert.Equal(["timelines", "timeline-skills"], manifest.OptionalModules.Select(module => module.Id));
        Assert.True(manifest.OptionalModules[0].DefaultSelected);
        Assert.False(manifest.OptionalModules[1].DefaultSelected);
    }

    [Fact]
    public void RejectsOptionalModuleThatMustStayRequired()
    {
        var json = $$"""
        {
          "schemaVersion": 1,
          "optionalModules": [
            { "id": "core", "displayKey": "updater.optional.core", "defaultSelected": false, "sizeBytes": 1, "fileCount": 0 }
          ],
          "files": [
            { "path": "Core/a.dll", "module": "core", "size": 1, "sha256": "{{Sha}}" }
          ]
        }
        """;

        Assert.False(UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(json), out _, out var error));
        Assert.Contains("must stay required", error);
    }

    [Fact]
    public void RejectsOptionalModuleWithoutMatchingFiles()
    {
        var json = $$"""
        {
          "schemaVersion": 1,
          "optionalModules": [
            { "id": "ghost", "displayKey": "updater.optional.ghost", "defaultSelected": true, "sizeBytes": 1, "fileCount": 3 }
          ],
          "files": [
            { "path": "Core/a.dll", "module": "core", "size": 1, "sha256": "{{Sha}}" }
          ]
        }
        """;

        Assert.False(UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(json), out _, out var error));
        Assert.Contains("not represented", error);
    }

    [Fact]
    public void ParsesValidLoaderPackage()
    {
        var json = $$"""
        {
          "schemaVersion": 1,
          "loader": {
            "version": "1.0.5",
            "files": [
              { "path": "Loader/AEAssist4.Loader.dll", "module": "loader", "size": 10, "sha256": "{{Sha}}" },
              { "path": "Loader/AEAssist4.Loader.json", "module": "loader", "size": 5, "sha256": "{{Sha}}" },
              { "path": "Loader/images/icon.png", "module": "loader", "size": 8, "sha256": "{{Sha}}" }
            ]
          },
          "files": [
            { "path": "Core/a.dll", "module": "core", "size": 1, "sha256": "{{Sha}}" }
          ]
        }
        """;

        var ok = UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(json), out var manifest, out var error);

        Assert.True(ok, error);
        Assert.NotNull(manifest!.Loader);
        Assert.Equal("1.0.5", manifest.Loader.Version);
        Assert.Equal(3, manifest.Loader.Files.Count);
    }

    [Theory]
    [InlineData("Loader/evil.exe")]
    [InlineData("Loader/images/evil.exe")]
    [InlineData("Loader/../AEAssist4.Loader.dll")]
    [InlineData("Loader/images/sub/icon.png")]
    [InlineData("Core/AEAssist4.Loader.dll")]
    public void RejectsInvalidLoaderPackagePaths(string badPath)
    {
        var json = $$"""
        {
          "schemaVersion": 1,
          "loader": {
            "version": "1.0.5",
            "files": [
              { "path": "Loader/AEAssist4.Loader.dll", "module": "loader", "size": 10, "sha256": "{{Sha}}" },
              { "path": "{{badPath}}", "module": "loader", "size": 5, "sha256": "{{Sha}}" }
            ]
          },
          "files": [
            { "path": "Core/a.dll", "module": "core", "size": 1, "sha256": "{{Sha}}" }
          ]
        }
        """;

        Assert.False(UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(json), out _, out _));
    }

    [Fact]
    public void RejectsLoaderDuplicatePathsExceedingLimitsAndPreservesLegacyCompatibility()
    {
        // 大小写重复路径。
        var duplicateJson = $$"""
        {
          "schemaVersion": 1,
          "loader": {
            "version": "1.0.5",
            "files": [
              { "path": "Loader/AEAssist4.Loader.dll", "module": "loader", "size": 10, "sha256": "{{Sha}}" },
              { "path": "Loader/images/icon.png", "module": "loader", "size": 10, "sha256": "{{Sha}}" },
              { "path": "Loader/images/ICON.png", "module": "loader", "size": 10, "sha256": "{{Sha}}" }
            ]
          },
          "files": [
            { "path": "Core/a.dll", "module": "core", "size": 1, "sha256": "{{Sha}}" }
          ]
        }
        """;
        Assert.False(UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(duplicateJson), out _, out var dupErr));
        Assert.Contains("Duplicate", dupErr);

        // 超过 64 文件上限。
        var overFileEntries = new List<string>
        {
            $$"""{ "path": "Loader/AEAssist4.Loader.dll", "module": "loader", "size": 10, "sha256": "{{Sha}}" }""",
        };
        for (var i = 0; i < 64; i++)
            overFileEntries.Add($$"""{ "path": "Loader/images/i{{i}}.png", "module": "loader", "size": 1, "sha256": "{{Sha}}" }""");
        var overFilesJson = $$"""
        {
          "schemaVersion": 1,
          "loader": {
            "version": "1.0.5",
            "files": [{{string.Join(",", overFileEntries)}}]
          },
          "files": [
            { "path": "Core/a.dll", "module": "core", "size": 1, "sha256": "{{Sha}}" }
          ]
        }
        """;
        Assert.False(UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(overFilesJson), out _, out var countErr));
        Assert.Contains("64", countErr);

        // 超过 64 MiB 上限。
        var overBytesJson = $$"""
        {
          "schemaVersion": 1,
          "loader": {
            "version": "1.0.5",
            "files": [
              { "path": "Loader/AEAssist4.Loader.dll", "module": "loader", "size": {{UpdateManifestParser.MaxLoaderTotalBytes + 1}}, "sha256": "{{Sha}}" }
            ]
          },
          "files": [
            { "path": "Core/a.dll", "module": "core", "size": 1, "sha256": "{{Sha}}" }
          ]
        }
        """;
        Assert.False(UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(overBytesJson), out _, out var sizeErr));
        Assert.Contains("invalid size", sizeErr);

        // 旧版不含 loader 字段与未知顶层字段的清单向后兼容。
        var legacyJson = $$"""
        {
          "schemaVersion": 1,
          "legacyUnknownField": { "nested": 123 },
          "files": [
            { "path": "Core/a.dll", "size": 1, "sha256": "{{Sha}}" }
          ]
        }
        """;
        Assert.True(UpdateManifestParser.TryParse(Encoding.UTF8.GetBytes(legacyJson), out var legacyManifest, out var legacyErr), legacyErr);
        Assert.Null(legacyManifest!.Loader);
    }

    private static byte[] BuildManifest(string path, string module)
    {
        var json = $$"""
        {
          "schemaVersion": 1,
          "files": [
            { "path": "{{path}}", "module": "{{module}}", "size": 1, "sha256": "{{Sha}}" }
          ]
        }
        """;

        return Encoding.UTF8.GetBytes(json);
    }
}
