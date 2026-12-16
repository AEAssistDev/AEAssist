using System.Text;
using AEAssist4.Loader.Updater;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Loader;

// versions.json：版本列表排序、latest 校验与非法输入拒绝。
public sealed class UpdateVersionCatalogTests
{
    [Fact]
    public void ParsesVersionsNewestFirstAndResolvesInstalledVersion()
    {
        const string json = """
            {
              "schemaVersion": 1,
              "latest": "1.0.2",
              "versions": [
                { "version": "1.0.0", "fileCount": 10, "totalBytes": 100 },
                { "version": "1.0.2", "fileCount": 12, "totalBytes": 120 },
                { "version": "1.0.1", "fileCount": 11, "totalBytes": 110 }
              ]
            }
            """;

        Assert.True(UpdateVersionCatalog.TryParse(Encoding.UTF8.GetBytes(json), out var catalog, out var error), error);
        Assert.NotNull(catalog);
        Assert.Equal("1.0.2", catalog.Latest);
        Assert.Equal(["1.0.2", "1.0.1", "1.0.0"], catalog.Versions.Select(item => item.Version));

        Assert.True(catalog.TryGet("1.0.1", out var info));
        Assert.Equal(11, info!.FileCount);
        Assert.False(catalog.TryGet("0.9.9", out _));
    }

    [Theory]
    [InlineData("""{ "schemaVersion": 2, "latest": "1.0.0", "versions": [] }""")]
    [InlineData("""{ "schemaVersion": 1, "latest": "1.0.0", "versions": [] }""")]
    [InlineData("""{ "schemaVersion": 1, "latest": "1.0.1", "versions": [{ "version": "1.0.0" }] }""")]
    [InlineData("""{ "schemaVersion": 1, "latest": "1.0.0", "versions": [{ "version": "1.0.0" }, { "version": "1.0.0" }] }""")]
    [InlineData("""{ "schemaVersion": 1, "latest": "1.0.0", "versions": [{ "version": "v1" }] }""")]
    public void RejectsInvalidIndexes(string json)
    {
        Assert.False(UpdateVersionCatalog.TryParse(Encoding.UTF8.GetBytes(json), out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void VersionNumberComparesNumerically()
    {
        Assert.True(UpdateVersionNumber.TryParse("1.10.0", out var newer));
        Assert.True(UpdateVersionNumber.TryParse("1.9.9", out var older));
        Assert.True(newer.CompareTo(older) > 0);
        Assert.False(UpdateVersionNumber.TryParse("1.0", out _));
    }

    [Fact]
    public void ParsesIndependentModulesDeterministicallyAndValidatesEntries()
    {
        const string json = """
            {
              "schemaVersion": 1,
              "latest": "1.0.7",
              "versions": [
                { "version": "1.0.7", "fileCount": 10, "totalBytes": 100 }
              ],
              "modules": {
                "timeline-skills": {
                  "version": "1.0.9",
                  "releaseId": "skills109",
                  "displayKey": "updater.optional.timelineSkills",
                  "defaultSelected": false,
                  "fileCount": 20,
                  "sizeBytes": 2048
                },
                "timelines": {
                  "version": "1.0.8",
                  "releaseId": "tl108",
                  "displayKey": "updater.optional.timelines",
                  "defaultSelected": true,
                  "fileCount": 12,
                  "sizeBytes": 1024
                }
              }
            }
            """;

        Assert.True(UpdateVersionCatalog.TryParse(Encoding.UTF8.GetBytes(json), out var catalog, out var error), error);
        Assert.NotNull(catalog);
        Assert.Equal(["timelines", "timeline-skills"], catalog.Modules.Select(static m => m.Id));
        Assert.True(catalog.TryGetModule("timelines", out var timelines));
        Assert.Equal("1.0.8", timelines!.Version);
        Assert.True(timelines.DefaultSelected);
    }

    [Theory]
    [InlineData("""{ "schemaVersion": 1, "latest": "1.0.0", "versions": [{ "version": "1.0.0" }], "modules": { "core": { "version": "1.0.1", "displayKey": "x" } } }""")]
    [InlineData("""{ "schemaVersion": 1, "latest": "1.0.0", "versions": [{ "version": "1.0.0" }], "modules": { "timelines": { "version": "bad", "displayKey": "x" } } }""")]
    [InlineData("""{ "schemaVersion": 1, "latest": "1.0.0", "versions": [{ "version": "1.0.0" }], "modules": { "timelines": { "version": "1.0.1", "displayKey": "" } } }""")]
    public void RejectsInvalidModuleEntries(string json)
    {
        Assert.False(UpdateVersionCatalog.TryParse(Encoding.UTF8.GetBytes(json), out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}
