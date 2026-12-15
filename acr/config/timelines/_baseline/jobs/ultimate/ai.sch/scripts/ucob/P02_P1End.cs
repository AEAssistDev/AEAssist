using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Scholar;

public sealed class P02_P1EndScript : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1-end");

        plan.AllowBurstWindow("p1-end", 0, 4355);

        plan.OnMechanic("p1-end", "p1-end_9912_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1转P2 天崩地裂（上天AOE交异想的幻光）")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p1-end", "p1-end_9920_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1转P2 陨石流（连击开疾风怒涛之计减伤+加速）")
            .UseCommand("mit.party.expedient");
        plan.OnMechanic("p1-end", "p1-end_9921_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1转P2 月华冲（分摊/死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
    }
}
