using System;
using System.IO;
using System.Linq;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 门禁的形状门禁：`.github/workflows/gate.yml` 必须一直是"两个 job + 半边不越界"。
//
// 这条不是给 CI 步骤的内容背书（内容归 `docs/combat-routine-release-baseline.md`），只钉三件事：
// `host` 与 `acr` 两个 job 都在；`host` 那一条里不出现任何 ACR 的路径；`acr` 那一条真的构建 ACR。
// 少了它，将来有人把一条 ACR 步骤塞回 `host`（或者只改注释里的 job 名）都不会有人红，
// 而"抽仓时 `host` 能整体搬走"正是拆分的核心承诺。
public sealed class GateWorkflowTests
{
    private static string Workflow() =>
        File.ReadAllText(Path.Combine(RepositoryRoots.Find(), ".github", "workflows", "gate.yml"));

    [Fact]
    public void TheWorkflowHasExactlyTheTwoHalfJobs()
    {
        var jobs = JobSections();

        Assert.Equal(["acr", "host"], jobs.Keys.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void TheHostJobDoesNotTouchTheAcrHalf()
    {
        // 注释也算在内：`host` 里连"acr/"这种字样都不该出现，否则读的人会以为它依赖 ACR。
        var host = JobSections()["host"];

        Assert.DoesNotContain("acr/", host, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist.ACR", host, StringComparison.Ordinal);
        Assert.DoesNotContain("JobPack", host, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAcrJobBuildsTheAcrSolution()
    {
        var acr = JobSections()["acr"];

        Assert.Contains("acr/AEAssist.ACR.sln", acr, StringComparison.Ordinal);
        Assert.Contains("acr/test/AEAssist4.CombatRoutine.AcrTests", acr, StringComparison.Ordinal);
    }

    // 按两个空格缩进的 job 名切段。缩进层次就是 YAML 里的 `jobs:` 下一层，所以这里不引 YAML 库。
    private static System.Collections.Generic.Dictionary<string, string> JobSections()
    {
        var lines = Workflow().Replace("\r\n", "\n").Split('\n');
        var jobsStart = Array.FindIndex(lines, line => line.TrimEnd() == "jobs:");
        Assert.True(jobsStart >= 0, "gate.yml 里找不到 `jobs:`");

        var sections = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);
        string? current = null;
        var buffer = new System.Text.StringBuilder();

        void Flush()
        {
            if (current is not null)
                sections[current] = buffer.ToString();
            buffer.Clear();
        }

        foreach (var line in lines.Skip(jobsStart + 1))
        {
            var isJobHeader = line.Length > 2 && line[0] == ' ' && line[1] == ' ' && line[2] != ' ';
            if (isJobHeader)
            {
                Flush();
                current = line.TrimEnd().TrimEnd(':').Trim();
                continue;
            }

            if (current is not null)
                buffer.AppendLine(line);
        }

        Flush();
        return sections;
    }
}
