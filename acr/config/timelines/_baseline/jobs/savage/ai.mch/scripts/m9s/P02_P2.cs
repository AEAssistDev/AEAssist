using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.Machinist;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 60_866, 75_866);
    }
}
