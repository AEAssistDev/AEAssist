using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Dragoon;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        // P3 全程为魔法伤害且无击退机制，仅维护 60s/120s 爆发控制窗口。
        plan.AllowBurstWindow("p3", 0, 13125);
        plan.AllowBurstWindow("p3", 53125, 61125);
        plan.AllowBurstWindow("p3", 113125, 133125);
        plan.AllowBurstWindow("p3", 173125, 181125);
    }
}
