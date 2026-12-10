using System.Text.Json.Nodes;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Diagnostics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 战斗循环的投影 section：键要分类、没有 rotation 时形状仍完整、诊断关掉时不发 verdicts。
//
// 这一层唯一要守住的是不缺口：查我的人是在查一个已经出问题的系统，"这个 section 不存在"
// 与"这个 section 现在没内容"必须分得开——前者让人去读源码，后者让人去读状态。
public sealed class DebugRpcCombatSectionsTests
{
    private static readonly string[] Expected = ["config", "frame", "identity", "scheduler", "state", "targetSelection", "verdicts", "window"];

    [Fact]
    public void NoRotationLoadedStillProducesWellFormedSections()
    {
        // 没有 rotation、没有帧——冷启动与"ACR 半死"两种现场的共同形状。
        // 七个 section 必须都在、都是对象：不许缺段、不许抛、不许回 404。
        var projector = new DebugProjector([Provider(new CombatScheduler())]);

        var projection = projector.Project();

        Assert.Empty(projection.Failures);
        Assert.Equal(Expected, projection.Sections.Select(pair => pair.Key).Order().ToArray());
        Assert.All(projection.Sections, pair => Assert.IsType<JsonObject>(pair.Value));
        Assert.Null(projection.Sections["identity"]!["rotationKey"]);
        Assert.Null(projection.Sections["frame"]!["player"]!["jobId"]);
    }

    [Fact]
    public void VerdictsIsNotPublishedWhenDiagnosticsAreOff()
    {
        // 一个空对象会被读成"什么都没发生"，而真相是"根本没在记"——所以这里必须是 NotPublished，
        // 并且 identity 里那个布尔要能把原因说出来。
        var off = Provider(new CombatScheduler(diagnosticsEnabled: false));
        var target = new JsonObject();

        Assert.False(off.Project("verdicts", target, DebugProjectionLimits.Default));
        Assert.Empty(target);

        // 开着的时候要真有内容，否则上面那条可以靠"永远返回 false"通过。
        var on = Provider(new CombatScheduler());
        var onTarget = new JsonObject();
        Assert.True(on.Project("verdicts", onTarget, DebugProjectionLimits.Default));
        Assert.True(onTarget["diagnosticsEnabled"]!.GetValue<bool>());
        Assert.NotNull(onTarget["counts"]!["submitFailure"]);
    }

    [Fact]
    public void BossModDiagnosticsExposeTheCurrentHintsAndTheReasonACastWaited()
    {
        var scheduler = new CombatScheduler();
        var cast = SchedulerScaffold.Intent(10, ActionLane.Gcd);
        using var rotation = new ScriptedRotation([new("spell", ResolverLane.Gcd)], [ResolverResult.Execute(cast)]);
        SchedulerScaffold.WithFrame(frame => scheduler.ExecuteFrame(
            frame with { ActionStates = new[] { SchedulerScaffold.ItemState(cast.ActionKey, 0) with { CastTimeMs = 1500 } } },
            SchedulerScaffold.State(100, gcd: 0) with { MaxCastTimeMs = 500, TankBusterAtMs = 1500 },
            new Host(), rotation, true, false));

        var projector = new DebugProjector([Provider(scheduler)]);
        Assert.Equal(500L, projector.Query("state.bossMod.maxCastTimeMs").Node!.GetValue<long>());
        Assert.Equal(1500L, projector.Query("state.bossMod.tankBusterAtMs").Node!.GetValue<long>());
        Assert.Equal("BossModCastTimeLimit", projector.Query("verdicts.lastCastBlock.reason").Node!.GetValue<string>());
        Assert.Equal(1500L, projector.Query("verdicts.lastCastBlock.castTimeMs").Node!.GetValue<long>());
    }

    private static CombatRoutineDebugStateProvider Provider(CombatScheduler scheduler)
        => new(new FakeService(Snapshot(scheduler)), new Configuration());

    private static CombatRoutineSnapshot Snapshot(CombatScheduler scheduler) => new(
        5,
        true,
        false,
        false,
        scheduler.Epoch,
        null,
        scheduler.LastWindow,
        scheduler.Attempts.ToArray(),
        scheduler.PlanState,
        scheduler.LastResult,
        scheduler.Diagnostics.ToArray(),
        default,
        scheduler.ActivePlanSnapshot,
        scheduler.LastFrame,
        scheduler.LastHostState,
        scheduler.Verdicts);

    // 只答 Snapshot 的替身：这一层读的全在快照里，不必抬出整套生产装配。
    private sealed class FakeService(CombatRoutineSnapshot snapshot) : ICombatRoutineService
    {
        public bool IsEnabled { get; set; }
        public bool IsPaused { get; set; }
        public bool IsStopped { get; set; }
        public bool IsAutoMitigationEnabled { get; set; }
        public bool IsBurstEnabled { get; set; } = true;
        public bool IsAoeEnabled { get; set; } = true;
        public CombatRoutineSnapshot Snapshot { get; } = snapshot;
        public ActionExecutionResult RequestSprint(string source = "ui-sprint") => default;
        public bool InvokeNamedCommand(string name, string? invokerKey = null) => false;
    }
}
