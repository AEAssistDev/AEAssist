using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Machinist;

public sealed class P03_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 0, 4_355);
        plan.AllowBurstWindow("p2", 109_355, 124_355);
    }
}
