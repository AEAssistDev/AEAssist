using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Dragoon;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        // P4 追尾波动（无之追踪为 Mechanic/Physical）不适用牵制，保留 08:05 120s 大爆发窗口。
        plan.AllowBurstWindow("p4", 50030, 70030);
    }
}
