using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Sage;

public sealed class P02_P1EndScript : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1-end");

        plan.AllowBurstWindow("p1-end", 0, 9355);

        plan.OnMechanic("p1-end_9912_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1转场 天崩地裂（高伤AOE交泛输血覆盖后续陨石流）")
            .UseCommand("mit.party.panhaima");
        plan.OnMechanic("p1-end_9920_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1转场 陨石流（连续点名高伤交整体论）")
            .UseCommand("mit.party.holos");
    }
}
