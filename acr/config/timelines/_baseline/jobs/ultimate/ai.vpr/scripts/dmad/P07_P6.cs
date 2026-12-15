using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Viper;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 10_607, 17_636);
        plan.AllowBurstWindow("p6", 65_472, 73_472);
        plan.AllowBurstWindow("p6", 130_607, 150_607);
        plan.AllowBurstWindow("p6", 185_472, 193_472);
        plan.AllowBurstWindow("p6", 250_607, 268_472);
    }
}
