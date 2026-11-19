using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// Probes the trajectory shape a quota compiler must emit: several action steps
/// separated by wait steps, then one wait that lands exactly on the period edge.
/// </summary>
public sealed class QuotaTrajectoryTests(ITestOutputHelper output)
{
    private const long KernelHorizonMs = 800_000;
    private const long PeriodMs = 360_000;
    private const int HeavyShot = 97;

    [Fact]
    public void SeveralActionsAndAWaitToThePeriodEdgeAreReplayable()
    {
        var kernel = new BardPlanningKernel(KernelHorizonMs);
        var start = kernel.CreateStart();

        var steps = new[]
        {
            PlanStep.FromAction(PlanAction.Of(HeavyShot, PlanActionKind.Gcd, PlanTarget.Self)),
            PlanStep.FromAction(PlanAction.Wait(2_500)),
            PlanStep.FromAction(PlanAction.Of(HeavyShot, PlanActionKind.Gcd, PlanTarget.Self)),
            PlanStep.FromAction(PlanAction.Wait(PeriodMs)),
        };

        var ok = PlanIndependentReplay.TryReplay(kernel, start, steps, PeriodMs, out var replay);
        output.WriteLine($"multi ok={ok} usable={replay.IsUsable} score={replay.Score} cumulative={replay.Cumulative} truncated={replay.IsTruncated} steps={replay.StepCount}");

        Assert.True(ok, "the multi-action trajectory must be independently replayable");
        Assert.True(replay.IsUsable);
        Assert.Equal(steps.Length, replay.StepCount);
        Assert.False(float.IsNaN(replay.Score));
    }

    [Fact]
    public void AnActionInsideThePartyWindowScoresAboveTheSameActionBeforeIt()
    {
        var kernel = new BardPlanningKernel(KernelHorizonMs);
        var start = kernel.CreateStart();

        var early = ScoreOf(kernel, start, 0);
        var inWindow = ScoreOf(kernel, start, 5_000);
        output.WriteLine($"early={early} inWindow={inWindow} delta={inWindow - early}");

        Assert.False(float.IsNaN(early));
        Assert.False(float.IsNaN(inWindow));
        Assert.True(inWindow > early, "the party window must make the deferred action worth more");
    }

    private static float ScoreOf(BardPlanningKernel kernel, in PlannerState start, long landingMs)
    {
        var steps = new[]
        {
            PlanStep.FromAction(landingMs > 0 ? PlanAction.Wait(landingMs) : PlanAction.Of(HeavyShot, PlanActionKind.Gcd, PlanTarget.Self)),
        };

        if (landingMs > 0)
        {
            steps = new[]
            {
                PlanStep.FromAction(PlanAction.Wait(landingMs)),
                PlanStep.FromAction(PlanAction.Of(HeavyShot, PlanActionKind.Gcd, PlanTarget.Self)),
                PlanStep.FromAction(PlanAction.Wait(PeriodMs)),
            };
        }
        else
        {
            steps = new[]
            {
                steps[0],
                PlanStep.FromAction(PlanAction.Wait(PeriodMs)),
            };
        }

        var ok = PlanIndependentReplay.TryReplay(kernel, start, steps, PeriodMs, out var replay);
        Assert.True(ok, $"landing at {landingMs} ms must be replayable");
        Assert.True(replay.IsUsable);
        return replay.Score;
    }
}
