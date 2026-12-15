using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.WhiteMage;

public sealed class P03_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 46417, 61417);
        plan.AllowBurstWindow("p2", 166417, 168746);

        plan.OnMechanic("p2_49740_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 终末双腕1（致命死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p2_49746_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 开场平砍（高伤死刑交神祝祷）")
            .UseCommand("mit.ally.benison")
            .Confirm("divine-benison", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47804_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 遗弃末世（致命全屏AOE交节制）")
            .UseCommand("mit.party.temperance")
            .Confirm("temperance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47833_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 过去终结（高伤多段AOE交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p2_47831_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 过去终结（高伤死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p2_47809_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 咏唱危机·散碎（高伤死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p2_47810_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 咏唱危机·波动（高伤死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p2_47805_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 制裁之光（致命全屏AOE交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p2_49746_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 尾声平砍（高伤死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p2_47823_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 破坏之翼（致命死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p2_49740_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 终末双腕2（致命死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
    }
}
