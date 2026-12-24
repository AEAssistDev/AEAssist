using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>多 rotation 包（特职 + 基础职业）的测试选项目辅助。</summary>
internal static class RotationTestPackage
{
    public static RotationInfo JobRotation(IRoutinePackage package, string folder)
    {
        var jobName = folder.EndsWith("AI", StringComparison.Ordinal) ? folder[..^2] : folder;
        return Enum.TryParse<JobId>(jobName, out var job)
            ? JobRotation(package, job)
            : Assert.Single(package.GetRotations());
    }

    public static RotationInfo JobRotation(IRoutinePackage package, JobId job)
        => Assert.Single(package.GetRotations(), rotation => rotation.SupportedJobs.Contains(job));
}
