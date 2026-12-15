using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.Dragoon;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        // 03:05..03:13 3分钟小爆发 / 04:05..04:25 4分钟爆发
        plan.AllowBurstWindow("p3", 37091, 45091);
        plan.AllowBurstWindow("p3", 97091, 117091);
    }
}
