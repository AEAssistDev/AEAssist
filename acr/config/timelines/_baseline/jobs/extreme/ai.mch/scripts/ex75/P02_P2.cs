using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Machinist;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 75395, 82270);
    }
}
