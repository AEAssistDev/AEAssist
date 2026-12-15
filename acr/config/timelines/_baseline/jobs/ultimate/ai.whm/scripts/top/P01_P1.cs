using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.WhiteMage;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1", "p1-end");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.HoldBurstWindow("p1-end", 0, 3384);
        plan.AllowBurstWindow("p1-end", 3384, 4586);

        plan.OnMechanic("p1_31741_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 欧米茄开场平砍（死刑保护交神祝祷）")
            .UseCommand("mit.ally.benison")
            .Confirm("divine-benison", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_31498_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 冲击波1（连线死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p1_31498_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 冲击波2（连线死刑交神祝祷）")
            .UseCommand("mit.ally.benison")
            .Confirm("divine-benison", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_31503_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 全能之主大功率波动炮P（高伤AOE交节制）")
            .UseCommand("mit.party.temperance")
            .Confirm("temperance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_31502_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 跟踪导弹P（分摊期高伤死刑交神祝祷）")
            .UseCommand("mit.ally.benison")
            .Confirm("divine-benison", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_31504_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 慢击杀扩散波动炮P（致命死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p1_31505_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 慢击杀波动炮P（多段AOE交全大赦）")
            .UseCommand("mit.party.plenary");
    }
}
