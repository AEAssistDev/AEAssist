using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Viper;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 31_927, 51_927);
        plan.AllowBurstWindow("p6", 116_852, 124_852);
        plan.AllowBurstWindow("p6", 151_927, 171_927);
        plan.AllowBurstWindow("p6", 176_852, 184_852);
    }
}
