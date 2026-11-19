using AEAssist4.BardAI.Trainer.Solver;

using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// 应对轴求解器的窗口落位：候选必须**结构性合法**，否则后面每一次配对都在拿非法世界做分母。
//
// 这里钉五件事：原样那条永远在候选里（冠军至少不能比原轴差）、窗长沿用轴自己的、
// 任何一窗跨了不可打段就整条候选作废、不越过战斗时长、以及预算上限不被突破。
public sealed class WindowPlacerTests
{
    private static FightSchedule World(long lengthMs, params (long StartMs, long EndMs, FightWindow Window)[] segments)
    {
        var list = segments.Select(segment => new FightSegment(segment.StartMs, segment.EndMs, segment.Window)).ToList();
        return new FightSchedule(list, lengthMs);
    }

    private static TimelineBurstWindow[] Windows(params (long StartMs, long EndMs)[] windows) =>
        windows.Select(window => new TimelineBurstWindow(window.StartMs, window.EndMs, TimelineBurstMode.Allowed)).ToArray();

    [Fact]
    public void TheAxisItsOwnPlacementIsAlwaysTheFirstCandidate()
    {
        var axis = Windows((2_000, 25_400), (122_600, 159_500), (243_600, 267_900));
        var schedule = World(400_000);

        var plans = WindowPlacer.Candidates(axis, schedule, [0, 5_000], [115_000, 120_000], 8);

        Assert.NotEmpty(plans);
        Assert.Equal(0, plans[0].ShiftMs);
        Assert.Equal(122_600 - 2_000, plans[0].CycleMs);
        Assert.Equal(3, plans[0].Windows.Count);
        Assert.Equal(2_000, plans[0].Windows[0].StartMs);
        Assert.Equal(25_400, plans[0].Windows[0].EndMs);
    }

    [Fact]
    public void WindowLengthsComeFromTheAxisNotFromTheSolver()
    {
        var axis = Windows((2_000, 25_400), (122_600, 159_500));
        var schedule = World(400_000);

        var plans = WindowPlacer.Candidates(axis, schedule, [10_000], [120_000], 8);
        var shifted = plans.First(plan => plan.ShiftMs == 10_000);

        Assert.Equal(23_400, shifted.Windows[0].EndMs - shifted.Windows[0].StartMs);
        Assert.Equal(36_900, shifted.Windows[1].EndMs - shifted.Windows[1].StartMs);
    }

    [Fact]
    public void AWindowThatCrossesAnUntargetableSegmentRejectsTheWholePlan()
    {
        // 30 000–40 000 不可选中；偏移 10 000 让首窗 [12 000, 35 400) 跨进去。
        var axis = Windows((2_000, 25_400), (122_600, 159_500));
        var schedule = World(400_000, (30_000, 40_000, FightWindow.Untargetable));

        var plans = WindowPlacer.Candidates(axis, schedule, [0, 10_000], [120_000], 8);

        Assert.DoesNotContain(plans, plan => plan.ShiftMs == 10_000);
        Assert.Contains(plans, plan => plan.ShiftMs == 0);
    }

    [Fact]
    public void APlanThatRunsPastTheFightLengthIsRejected()
    {
        var axis = Windows((2_000, 25_400), (122_600, 159_500), (243_600, 267_900));
        var schedule = World(250_000);

        var plans = WindowPlacer.Candidates(axis, schedule, [15_000], [125_000], 8);

        // 首窗 17 000 起的第三窗会越过 250 000，因此这一档必须整条缺席。
        Assert.DoesNotContain(plans, plan => plan.ShiftMs == 15_000 && plan.CycleMs == 125_000);
        Assert.All(plans, plan => Assert.All(plan.Windows, window => Assert.True(window.EndMs <= 250_000)));
    }

    [Fact]
    public void TheBudgetCapsHowManyCandidatesAreEverTried()
    {
        var axis = Windows((2_000, 25_400), (122_600, 159_500), (243_600, 267_900), (390_900, 418_700));
        var schedule = World(600_000);

        var plans = WindowPlacer.Candidates(axis, schedule, [0, 5_000, 10_000], [110_000, 115_000, 120_000, 125_000], 5);

        Assert.Equal(5, plans.Count);
    }

    [Fact]
    public void AnAxisWithoutWindowsYieldsNoCandidates()
    {
        var plans = WindowPlacer.Candidates([], World(300_000), [0], [120_000], 4);

        Assert.Empty(plans);
    }
}
