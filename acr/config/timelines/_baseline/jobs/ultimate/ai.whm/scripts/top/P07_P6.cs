using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.WhiteMage;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 40381, 55381);
        plan.AllowBurstWindow("p6", 160381, 175381);
        plan.HoldBurstWindow("p6", 241126, 245884);

        plan.OnMechanic("p6_32788_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 西格玛代码＊能＊（致命AOE交节制）")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p6_31602_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 西格玛超能脉冲（运动会死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p6_33197_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 西格玛后太阳射线1（致命死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p6_31490_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 西格玛后太阳射线2（致命死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p6_32789_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 欧米茄代码＊能＊（致命AOE交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p6_33040_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 欧米茄远处世界（二运高伤死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p6_33197_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 欧米茄后太阳射线1（致命死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p6_31490_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 欧米茄后太阳射线2（致命死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p6_32626_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 盲信（转P6前全屏高伤AOE交全大赦）")
            .UseCommand("mit.party.plenary");
    }
}
