using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Viper;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 0, 13_125);
        plan.AllowBurstWindow("p3", 53_125, 61_125);
        plan.AllowBurstWindow("p3", 113_125, 133_125);
        plan.AllowBurstWindow("p3", 173_125, 181_125);
    }
}
