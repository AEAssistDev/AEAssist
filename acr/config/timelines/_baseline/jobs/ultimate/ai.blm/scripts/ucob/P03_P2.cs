using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.BlackMage;

public sealed class P03_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 0, 9355);
        plan.AllowBurstWindow("p2", 109355, 129355);
    }
}
