using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Gunbreaker;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.OnMechanic("p3", "p3_19072_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 神罚射线（开场致命死刑交铁壁）")
            .UseCommand("mit.self.rampart");

        plan.OnMechanic("p3", "p3_19072_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 神罚射线（开场致命死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum");

        plan.OnMechanic("p3", "p3_19074_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 圣炎（后续致命死刑交星云）")
            .UseCommand("mit.self.nebula");

        plan.OnMechanic("p3", "p3_19074_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 圣炎（后续致命死刑叠极光抬血）")
            .UseCommand("mit.self.aurora");
    }
}
