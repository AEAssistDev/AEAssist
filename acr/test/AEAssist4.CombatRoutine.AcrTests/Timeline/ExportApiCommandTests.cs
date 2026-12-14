using System.Diagnostics;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Validation;
using Xunit;

namespace AEAssist4.CombatRoutine.AcrTests.Timeline;

/// <summary>
/// <c>export-api</c> 与参数化时间轴脚本 L4 校验回归测试：
/// 1. 验证 CLI <c>export-api</c> 对 <c>BardAI</c> 生成确定性的 <c>timeline-api.md</c> 与 <c>timeline-api.json</c>；
/// 2. 验证参数化 <c>context.InvokeCommand(...)</c> C# 脚本通过 L4 沙箱编译与运行门禁。
/// </summary>
public sealed class ExportApiCommandTests
{
    [Fact]
    public void ExportApiCliProducesDeterministicMarkdownAndJsonForBardAi()
    {
        var acrDir = CapabilitiesCommand.TryResolveAcrDirectory(null);
        Assert.NotNull(acrDir);

        var validatorDll = Path.GetFullPath(Path.Combine(
            AEAssist4.CombatRoutine.Tests.RepositoryRoots.OutputRoot(),
            "Output",
            "Tools",
            "Timeline.Validator",
            "AEAssist4.Timeline.Validator.dll"));
        Assert.True(File.Exists(validatorDll), $"Validator DLL not found at {validatorDll}");

        var outDir = Path.Combine(Path.GetTempPath(), "ae-export-api-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var exit1 = RunCli(validatorDll, $"export-api --acr-dir \"{acrDir}\" --acr BardAI --out-dir \"{outDir}\"");
            Assert.Equal(0, exit1);

            var mdPath = Path.Combine(outDir, "timeline-api.md");
            var jsonPath = Path.Combine(outDir, "timeline-api.json");
            Assert.True(File.Exists(mdPath));
            Assert.True(File.Exists(jsonPath));

            var mdFirst = File.ReadAllText(mdPath);
            var jsonFirst = File.ReadAllText(jsonPath);

            Assert.Contains("AI Bard", mdFirst);
            Assert.Contains("`ai.bard`", mdFirst);
            Assert.Contains("## Minimal `ITimelineScript` Template", mdFirst);
            Assert.Contains("mit.party.troubadour", mdFirst);
            Assert.Contains("ActiveSong", mdFirst);

            using (var doc = JsonDocument.Parse(jsonFirst))
            {
                Assert.Equal("AEAssist.ACR.BardAI", doc.RootElement.GetProperty("packageId").GetString());
                Assert.Equal("ai.bard", doc.RootElement.GetProperty("rotationId").GetString());
                Assert.True(doc.RootElement.GetProperty("commands").GetArrayLength() > 0);
                Assert.True(doc.RootElement.GetProperty("jobGaugeFields").GetArrayLength() > 0);
            }

            // 二次导出完全一致（确定性，无时间戳变动）。
            var exit2 = RunCli(validatorDll, $"export-api --acr-dir \"{acrDir}\" --acr BardAI --out-dir \"{outDir}\"");
            Assert.Equal(0, exit2);
            Assert.Equal(mdFirst, File.ReadAllText(mdPath));
            Assert.Equal(jsonFirst, File.ReadAllText(jsonPath));
        }
        finally
        {
            if (Directory.Exists(outDir))
                Directory.Delete(outDir, recursive: true);
        }
    }

    [Fact]
    public void L4ValidatorAcceptsParameterizedInvokeCommandScript()
    {
        var acrDir = CapabilitiesCommand.TryResolveAcrDirectory(null);
        Assert.NotNull(acrDir);
        var manifest = CapabilitiesCommand.ExportFromAcrDirectory(acrDir!, "BardAI").Single().Manifest;

        var tempDir = Path.Combine(Path.GetTempPath(), "ae-l4-param-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var scriptPath = Path.Combine(tempDir, "ParamHook.cs");
            File.WriteAllText(scriptPath, """
                using AEAssist4.CombatRoutine.Contracts;

                namespace TestL4Scripts;

                public sealed class ParamHook : ITimelineScript
                {
                    public void OnFightStart(ITimelineScriptContext context)
                    {
                        context.InvokeCommand("mit.party.troubadour", "reason", TimelineValue.FromUtf8String("opener"));
                    }

                    public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }

                    public void OnFrame(in CombatFrame frame, ITimelineScriptContext context)
                    {
                        if (frame.Encounter.CombatElapsedMs == 500)
                        {
                            context.InvokeCommand(
                                "SuppressBurst",
                                ("durationMs", TimelineValue.FromDurationMs(3000)),
                                ("silent", TimelineValue.FromBool(true)));
                        }
                    }

                    public void OnFightEnd(ITimelineScriptContext context) { }
                }
                """);

            var jobPath = Path.Combine(tempDir, "m1s.job.json");
            var jobJson = """
                {
                  "schemaVersion": 4,
                  "kind": "job",
                  "acrId": "ai.bard",
                  "encounterId": "m1s",
                  "encounterHash": "dummy",
                  "scripts": [ "ParamHook.cs" ],
                  "rules": []
                }
                """;
            File.WriteAllText(jobPath, jobJson);

            using var jobDoc = JsonDocument.Parse(jobJson);
            var ctx = new ParsedValidationContext(null, jobDoc.RootElement, null, "ai.bard", "m1s");
            var (findings, _) = TimelineL4Validator.Validate(ctx, publication: null, manifest, jobPath);

            Assert.DoesNotContain(findings, static f => f.Severity == ValidationSeverity.Error);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private static int RunCli(string dllPath, string arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = $"exec \"{dllPath}\" {arguments}",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            }
        };
        process.Start();
        _ = process.StandardOutput.ReadToEnd();
        _ = process.StandardError.ReadToEnd();
        process.WaitForExit(30_000);
        return process.ExitCode;
    }
}
