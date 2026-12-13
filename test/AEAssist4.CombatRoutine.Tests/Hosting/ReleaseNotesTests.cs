using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Framework.Windows;
using AEAssist4.Simulator.DalamudMock;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 从真实的配置快照和内嵌日志验证升级边界，不调用 ImGui。
public sealed class ReleaseNotesTests
{
    [Fact]
    public void CatalogIgnoresInvalidAndFutureVersionsAndOrdersNumerically()
    {
        using var stream = new MemoryStream("""
            {"1.0.9":[],"invalid":[],"1.0.11":[],"1.0.10":[{"zh":"a","en":"b","category":"fix"},{"zh":"c","en":"d"}],"1.0.1.2":[]}
            """u8.ToArray());
        var notes = ReleaseNotes.Read(stream, new Version(1, 0, 10));
        Assert.Equal(["1.0.10", "1.0.9"], notes.Select(r => r.Version.ToString()));
        Assert.Equal(new ReleaseNote("a", "b", "fix"), notes[0].Items[0]);
        Assert.Null(notes[0].Items[1].Category);
    }

    [Theory]
    [InlineData(null, false, false, "1.0.3")]
    [InlineData("1.0.1", false, true, "1.0.1")]
    [InlineData("1.0.3", false, false, "1.0.3")]
    [InlineData("1.0.10", false, false, "1.0.10")]
    [InlineData("1.0.1", true, false, "1.0.1")]
    [InlineData(null, true, false, null)]
    public void OnlyUpgradesScheduleNotesAndConstructionDoesNotMarkThemRead(
        string? previous, bool debug, bool expectedPending, string? expectedBaseline)
    {
        using var directory = new TemporaryDirectory();
        var config = new Configuration { LastSeenReleaseVersion = previous };
        var page = new ReleaseNotesPage(config, new MockPluginInterface(null!, directory.Path),
            new StubLocalization(), new CoreVersionInfo("v1.0.3", "1.0.3", debug));
        Assert.Equal(expectedPending, page.Pending);
        Assert.Equal(expectedBaseline, config.LastSeenReleaseVersion);
    }

    [Fact]
    public void UpgradeFromLegacyLoaderSurvivesReloadBeforeFirstDraw()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "runtime-state.json");
        File.WriteAllText(path, """
            {"releaseVersion":"1.0.3","pendingApply":{"hasPreviousSnapshot":true,"previousReleaseVersion":"1.0.1"}}
            """);
        var version = new CoreVersionInfo("v1.0.3", "1.0.3", false);
        Assert.Null(ReleaseNotes.PreviousInstallation(directory.Path, new Version(1, 0, 2)));
        var first = new ReleaseNotesPage(new Configuration(), new MockPluginInterface(null!, directory.Path), new StubLocalization(), version);
        Assert.True(first.Pending);
        File.Delete(path);
        var plugin = new MockPluginInterface(null!, directory.Path);
        var saved = Assert.IsType<Configuration>(plugin.GetPluginConfig());
        Assert.Equal("1.0.1", saved.LastSeenReleaseVersion);
        Assert.True(new ReleaseNotesPage(saved, plugin, new StubLocalization(), version).Pending);
    }
}
