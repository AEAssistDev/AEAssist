using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Viper;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 0, 10_088);
        plan.AllowBurstWindow("p4", 47_703, 55_703);
    }
}
