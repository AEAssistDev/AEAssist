using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Viper;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.HoldBurstWindow("p2", 0, 6_102);
        plan.AllowBurstWindow("p2", 15_395, 23_395);
        plan.AllowBurstWindow("p2", 75_395, 82_270);
    }
}
