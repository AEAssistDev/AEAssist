using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// `--schedule=` 的 CLI 解析链：boss 轴从 `Schedules/*.json` 注册进 `Resolve`、episode 时长跟着轴走，
/// 以及 Free-150 陷阱的修复——**显式给了非 free 的时间轴时，控制场景不再钉死 150 秒**。
/// 钉的缺陷：`BardEpisodeRunner.Run` 是 `scenario.DurationMs ?? options.DurationMs`，而
/// `EpisodeScenario.Free` 钉 150_000，于是 `trace --schedule=lindwurm` 只跑前 150 秒、
/// 209.9 秒起的窗口一个都没走到，读数却"看着正常"。
/// </summary>
public class ScheduleCliTests
{
    [Fact]
    public void ParseResolvesBossSchedulesFromFileAndSizesTheEpisode()
    {
        var options = CliOptions.Parse(["trace", "--schedule=lindwurm"]);

        // 轴来自 Schedules/lindwurm.json（Parse 内部先 LoadDirectory 再 Resolve）。
        var segment = Assert.Single(options.Schedule!.Segments);
        Assert.Equal(209_900, segment.StartMs);
        Assert.Equal(221_500, segment.EndMs);

        // 没给 --episode-ms：时长按轴的声明总长，而不是默认 150 秒。
        Assert.Equal(390_000L, (long)options.Episode.DurationMs);

        // Free-150 修复：free 控制场景放开钉死的时长，跑满整条轴。
        var free = Assert.Single(options.ResolveScenarios(allWhenUnspecified: false));
        Assert.Null(free.DurationMs);
        Assert.All(options.ResolveScenarios(allWhenUnspecified: true), scenario => Assert.Null(scenario.DurationMs));
    }

    [Fact]
    public void ParseKeepsTheFreeScenarioAt150SecondsByDefault()
    {
        // 不给 --schedule：free 场景保留 150 秒钉住值（够看到第二个 2 分钟爆发窗口），
        // 这是文档化行为，不许被修复顺手改掉。`--schedule=free` 显式写出来同样保留。
        foreach (var args in new[] { new[] { "trace" }, new[] { "trace", "--schedule=free" } })
        {
            var options = CliOptions.Parse(args);
            Assert.Same(FightSchedules.Free, options.Schedule);
            Assert.Equal(150_000, Assert.Single(options.ResolveScenarios(allWhenUnspecified: false)).DurationMs);
        }
    }

    [Fact]
    public void RespectScheduleDurationOnlyUnpinsScenariosWithoutTheirOwnTimeline()
    {
        // 控制场景（无自带 Schedule）：放开时长，交给 --schedule 的轴。
        var released = EpisodeScenarios.RespectScheduleDuration(EpisodeScenarios.Standard);
        Assert.All(released, scenario => Assert.Null(scenario.DurationMs));

        // 自带时间轴的场景（mix* 这类）：时长是场景数据的一部分，一个字不动。
        var windowed = new EpisodeScenario("windowed-probe", Schedule: FightSchedules.Demo, DurationMs: 600_000);
        var kept = Assert.Single(EpisodeScenarios.RespectScheduleDuration([windowed]));
        Assert.Equal(600_000, kept.DurationMs);
        Assert.Same(FightSchedules.Demo, kept.Schedule);
    }
}
