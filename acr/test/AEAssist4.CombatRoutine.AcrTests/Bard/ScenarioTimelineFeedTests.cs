using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.CombatRoutine.Training;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 策略侧的时间轴门禁：`eval scenario` / `analyze deviation` 走的 `ScenarioRunner` + `RoutineHost`
// 必须把轴交进**策略**，而不只是让世界拦住动作。
//
// 这两种"接了轴"读数完全不同：世界侧管"打不到"，策略侧管"知道未来"。接线之前
// `RoutineHost` 从不给 `_observation.Timeline` 赋值，`BardTimelineProjection` 在 `!HasFacts`
// 处早退、`TimelineEventCount` 恒 0、爆发开/关退回"固定周期"退化路径——而世界照样拦动作，
// 于是所有读数看起来都正常，只是策略是个瞎子。这条门禁钉的就是"策略真的读到了轴"。
//
// 夹具用 `m2s`：两段不可选中窗 + 一段爆发窗 + 目标表 + 声明总长 573300ms，四条轴事实同时在场，
// 断言就不只是"没早退"，而是"表里确实有东西、终点确实落到位、爆发窗沿确实按轴翻转"。
public class ScenarioTimelineFeedTests
{
    // 与命令行 `--allow-research` 同一个开关（`TrainingWorld.Create` 的门）。
    static ScenarioTimelineFeedTests() => TrainingWorld.Configure(allowResearch: true);

    private static string SequencesPath => Path.Combine(
        RepositoryRoot.ArtifactParent,
        "artifacts",
        "fflogs",
        ScenarioConstants.HeldOutSet,
        FflogsSequenceImporter.SequencesFileName);

    [Fact]
    public void TheScenarioRunnerFeedsTheTimelineIntoThePolicyHost()
    {
        if (!File.Exists(SequencesPath))
        {
            Console.WriteLine($"skipped: '{SequencesPath}' is absent (artifacts/ is gitignored; run fflogs-v2-import first).");
            return;
        }

        var schedulePath = Path.Combine(TrainingWorld.SchedulesDirectory, "m2s.json");
        Assert.True(File.Exists(schedulePath), $"'{schedulePath}' is missing");
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);

        var parse = FflogsSequenceImporter.ReadSequences(SequencesPath)
            .OrderBy(static row => row.Rank)
            .First();
        var landscape = ScenarioLandscape.Bind(
            parse, "m2s", FightSchedules.Resolve("m2s"), schedulePath, scheduleHash: null);

        // 跑完整长度：`eval scenario` 就是这么跑的，截短会让"终点事件有没有落进表"的判据变松
        // （终点在 573300ms，截到 30 秒时它还在很远的未来，照样在表里，但读数不代表那一场）。
        RoutineHost? host = null;
        var reading = ScenarioRunner.Run(
            parse,
            ScenarioConstants.HeldOutSet,
            inspect: captured => host = captured,
            landscape: landscape,
            windowMs: 170_000);

        Assert.Null(reading.Error);
        Assert.NotNull(host);

        // 1. 宿主手里的轴不是 `Empty`：这一条是对"没人赋值"的直接反证。
        Assert.NotSame(BardTimeline.Empty, host!.Timeline);
        Assert.True(host.Timeline.HasFacts, "the host timeline has no facts");

        // 2. 投影真的把事件写进了状态。**峰值**而不是末帧：逐帧表只收严格未来的事件，
        //    末尾必然回落，用末帧判会把一场接好的轴读成没接上（m2s 的末帧是 1）。
        Assert.True(
            host.TimelineEventPeak > 0,
            $"the projection wrote no timeline event (peak={host.TimelineEventPeak})");
        Assert.True(host.TimelineEventsAtEnd >= 0);

        // 3. 轴的终点落到位：`CombatEnd` 事件在规划时基上，`AtMs` 就是声明总长；
        //    标量 `CombatEndMs` 同时被帧投影填上同一个值（来源 `Estimated`/`Inferred`，
        //    是轴的估计总长，不是观测到的击杀时刻）。两者分工：事件给推进边界，标量给估值/终局判定。
        //    m2s 的重放（466 749 ms）比声明总长短，所以末帧时终点仍在未来。
        Assert.Equal(573_300, host.CombatEndEventMs);
        Assert.Equal(573_300, host.CombatEndMs);

        // 4. 爆发窗沿按轴翻转：m2s 的第一段 `burstWindows` 从 2000ms 起，窗沿在它之后的第一帧
        //    （`TimelineElapsedMs` 与帧时刻同源，误差不超过一个决策间隔）。
        Assert.NotEmpty(host.BurstEdges);
        var firstOpen = host.BurstEdges.First(static edge => edge.Open);
        Assert.InRange(firstOpen.AtMs, 1_500, 2_600);
        Assert.True(
            host.BurstEdges.Count(static edge => !edge.Open) > 0,
            "no falling burst edge was observed, so the windows never closed");
    }
}
