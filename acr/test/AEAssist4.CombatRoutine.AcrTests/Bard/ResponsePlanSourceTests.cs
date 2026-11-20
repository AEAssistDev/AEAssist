using AEAssist.ACR.BardAI.Policy;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// R2.3：训练器的排班来源与生产同一条 `BardResponseStore` 判据——按副本轴内容哈希查，
// 命中用应对轴翻出来的那一份，落空（无应对轴 / 哈希对不上 / 翻不成排班）退回出厂默认。
public sealed class ResponsePlanSourceTests
{
    [Fact]
    public void AShippedAxisResolvesItsResponsePlan()
    {
        // 随源码走的 m2s 轴与它旁边的应对轴：store 命中，翻出来的排班就是生产默认。
        // 这条相等关系是 R2.5「接入后三轴逐位不变」的结构性前提。
        var source = LandscapeSource.FromFile(Path.Combine(TrainingWorld.SchedulesDirectory, "m2s.json"));
        var resolved = source.ResolvedPlan;

        Assert.True(resolved.Applied);
        Assert.Equal(BardResponseMiss.None, resolved.Miss);
        Assert.Null(resolved.Reason);
        Assert.Equal(
            ScheduleFingerprint.ProductionDefault,
            ScheduleFingerprint.Of(resolved.Plan, resolved.Parameters));
    }

    [Fact]
    public void AStaleResponseFallsBackToTheProductionDefault()
    {
        // 应对轴是给 m2s 解的，拿 m1s 的副本轴去查：哈希对不上。
        // 生产侧这一对文件在解析期就会被拒（`TimelineResponseWindows.Bind` 抛），
        // 但 store 这条路径（换轴、共享目录、不同版本）必须能落到出厂并把原因报出来。
        var axisPath = Path.Combine(TrainingWorld.SchedulesDirectory, "m1s.json");
        var responsePath = Path.Combine(TrainingWorld.SchedulesDirectory, "responses", "m2s.json");
        var resolved = ResponsePlanSource.Resolve(
            LandscapeSource.ReadCopyAxis(File.ReadAllText(axisPath), axisPath),
            File.ReadAllText(responsePath),
            responsePath);

        Assert.False(resolved.Applied);
        Assert.Equal(BardResponseMiss.HashMismatch, resolved.Miss);
        Assert.Equal(SchedulePlan.Default.SongAxis, resolved.Plan.SongAxis);
        Assert.Equal(SchedulePlan.Default.BurstHead, resolved.Plan.BurstHead);
        Assert.Equal(BardPolicyParameters.Default.SongCutWeaveLeadMs, resolved.Parameters.SongCutWeaveLeadMs);
    }

    [Fact]
    public void NoResponseAtAllIsTheProductionDefault()
    {
        var axisPath = Path.Combine(TrainingWorld.SchedulesDirectory, "m2s.json");
        var resolved = ResponsePlanSource.Resolve(
            LandscapeSource.ReadCopyAxis(File.ReadAllText(axisPath), axisPath), null, "<none>");

        Assert.False(resolved.Applied);
        Assert.Equal(BardResponseMiss.NoResponse, resolved.Miss);
        Assert.Equal(ScheduleFingerprint.ProductionDefault, ScheduleFingerprint.Of(resolved.Plan, resolved.Parameters));
    }
}
