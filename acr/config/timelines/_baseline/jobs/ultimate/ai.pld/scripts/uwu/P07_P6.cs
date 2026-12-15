using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Paladin;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 50029, 57928);

        plan.OnMechanic("p6_11137_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 以太炸弹（二运撞球全团高伤开神圣幕帘）")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_11081_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 中高压（点名死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p6_11099_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 灼热咆哮（支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p6_11137_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 以太炸弹（二运撞球死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p6_11137_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 以太炸弹（二运三连球死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p6_11081_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 中高压（死刑开警戒）")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_11137_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 以太炸弹（支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p6_11131_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 追踪射线（二运收尾死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
    }
}
