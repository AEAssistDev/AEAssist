using System.Text.Json;
using AEAssist4.CombatRoutine.Training;
using AEAssist4.Timeline.Validator.Validation;
using Xunit;

namespace AEAssist4.CombatRoutine.AcrTests.Timeline;

/// <summary>
/// Phase 4 <c>verify-acr</c> 离线 ACR 自检子命令回归测试：
/// 验证真实 <c>BardAI</c> 通过加载/冻结/能力导出/无头战斗仿真烟雾检查，
/// 并验证空目录、缺失 ACR 或损坏包目录返回退出码 1 与结构化失败记录。
/// </summary>
[Collection("CoreLogger Dalamud sink")]
public sealed class VerifyAcrCommandTests
{
    [Fact]
    public void VerifyAcrSucceedsOnBuiltBardAiAndExportsCapabilities()
    {
        var acrDir = CapabilitiesCommand.TryResolveAcrDirectory(null);
        Assert.NotNull(acrDir);

        var tempDir = CreateTempDir();
        try
        {
            var exportDir = Path.Combine(tempDir, "caps");
            var reportPath = Path.Combine(tempDir, "verify-report.json");

            var (exitCode, report) = VerifyAcrCommand.Run(
                acrDir,
                acrFilter: "BardAI",
                durationSec: 10,
                exportCapabilitiesPath: exportDir,
                jsonReportPath: reportPath);

            Assert.Equal(0, exitCode);
            Assert.NotNull(report);
            Assert.True(report!.Passed, report.Summary);
            var entry = Assert.Single(report.Results);
            Assert.Equal("BardAI", entry.FolderName);
            Assert.Equal("ai.bard", entry.RotationId);
            Assert.True(entry.Passed);
            Assert.Equal("simulation", entry.SmokeMode);
            Assert.True(entry.Casts > 0, "Expected BardAI to execute at least one cast during 10s dummy smoke.");
            Assert.True(entry.ActionCatalogCount > 0);
            Assert.True(entry.CommandCount > 0);
            Assert.True(entry.MutationCount > 0);
            Assert.Empty(entry.Errors);

            var exportedFile = Path.Combine(exportDir, "BardAI.capabilities.json");
            Assert.True(File.Exists(exportedFile));
            var manifest = CapabilitiesCommand.DeserializeManifest(File.ReadAllText(exportedFile));
            Assert.Equal("ai.bard", manifest.AcrId);

            Assert.True(File.Exists(reportPath));
            using var doc = JsonDocument.Parse(File.ReadAllText(reportPath));
            Assert.True(doc.RootElement.GetProperty("passed").GetBoolean());
        }
        finally
        {
            DeleteTempDir(tempDir);
            JobPacks.RegisterAll();
        }
    }

    [Fact]
    public void VerifyAcrFailsWithExitCode1OnEmptyMissingOrBrokenAcrDirectory()
    {
        var tempDir = CreateTempDir();
        try
        {
            // 1. 空目录（无任何 ACR 子文件夹）→ exit 1 + 结构化错误。
            var emptyDir = Path.Combine(tempDir, "empty-acr");
            Directory.CreateDirectory(emptyDir);
            var (emptyExit, emptyReport) = VerifyAcrCommand.Run(emptyDir, durationSec: 5);
            Assert.Equal(1, emptyExit);
            Assert.NotNull(emptyReport);
            Assert.False(emptyReport!.Passed);
            Assert.NotEmpty(emptyReport.Errors);

            // 2. 损坏包目录（缺少入口 DLL 或损坏的 PE 文件）→ exit 1 + LoadReason=PrepareFailed。
            var brokenRoot = Path.Combine(tempDir, "broken-root");
            var brokenFolder = Path.Combine(brokenRoot, "BrokenAcr");
            Directory.CreateDirectory(brokenFolder);
            File.WriteAllText(Path.Combine(brokenFolder, "BrokenAcr.dll"), "not-a-valid-pe-assembly");
            var brokenReportPath = Path.Combine(tempDir, "broken-report.json");

            var (brokenExit, brokenReport) = VerifyAcrCommand.Run(
                brokenRoot,
                durationSec: 5,
                jsonReportPath: brokenReportPath);

            Assert.Equal(1, brokenExit);
            Assert.NotNull(brokenReport);
            Assert.False(brokenReport!.Passed);
            var entry = Assert.Single(brokenReport.Results);
            Assert.Equal("BrokenAcr", entry.FolderName);
            Assert.False(entry.Passed);
            Assert.Equal("PrepareFailed", entry.LoadReason);
            Assert.NotEmpty(entry.Errors);
            Assert.True(File.Exists(brokenReportPath));

            // 3. --acr 过滤不存在的 ACR → exit 1。
            var builtAcrDir = CapabilitiesCommand.TryResolveAcrDirectory(null);
            Assert.NotNull(builtAcrDir);
            var (missingExit, missingReport) = VerifyAcrCommand.Run(builtAcrDir, acrFilter: "nonexistent.acr", durationSec: 5);
            Assert.Equal(1, missingExit);
            Assert.NotNull(missingReport);
            Assert.False(missingReport!.Passed);
        }
        finally
        {
            DeleteTempDir(tempDir);
            JobPacks.RegisterAll();
        }
    }

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "ae-verify-acr-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteTempDir(string path)
    {
        if (Directory.Exists(path))
        {
            try { Directory.Delete(path, recursive: true); }
            catch { /* ignore temp cleanup lock */ }
        }
    }
}
