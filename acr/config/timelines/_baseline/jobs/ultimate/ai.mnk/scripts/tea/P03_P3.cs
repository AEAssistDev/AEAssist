using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Monk;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.OnMechanic("p3_18539_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 阿尔法之剑（时停不可选中期间连击交真言增疗）")
            .UseCommand("mit.party.mantra");

        plan.OnMechanic("p3_19072_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 神罚射线（时停后致命死刑开金刚极意自保）")
            .UseCommand("mit.self.riddle_of_earth");
    }
}
