using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Viper;

public sealed class P08_P7Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p7");

        plan.HoldBurstWindow("p7", 0, 58_324);
        plan.AllowBurstWindow("p7", 58_324, 78_324);
        plan.AllowBurstWindow("p7", 92_403, 100_403);
        plan.AllowBurstWindow("p7", 152_403, 160_403);
        plan.AllowBurstWindow("p7", 178_324, 198_324);
        plan.AllowBurstWindow("p7", 212_403, 220_403);
        plan.AllowBurstWindow("p7", 272_403, 280_403);
        plan.AllowBurstWindow("p7", 298_324, 318_324);
    }
}
