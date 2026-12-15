using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Dragoon;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        // P2 开场 0..6.1s 为转场不可选中，延后至 15.4s 开启小爆发，75.4s 起手大爆发衔接 P3。
        plan.AllowBurstWindow("p2", 15395, 23395);
        plan.AllowBurstWindow("p2", 75395, 82270);
    }
}
