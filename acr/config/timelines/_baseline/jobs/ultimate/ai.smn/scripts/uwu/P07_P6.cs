using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Summoner;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 0, 1212);
        plan.AllowBurstWindow("p6", 50029, 57928);
    }
}
