using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Gunbreaker;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 40_381, 55_381);
        plan.AllowBurstWindow("p6", 160_381, 175_381);
        plan.AllowBurstWindow("p6", 218_287, 226_287);
        plan.HoldBurstWindow("p6", 241_126, 245_884);

        plan.OnMechanic("p6", "p6_32788_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 代码：＊能＊（西格玛）（开场致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_31602_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 超能脉冲（西格玛激光死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum");

        plan.OnMechanic("p6", "p6_31493_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 清除记忆污染S（西格玛期魔法AOE交光之心）")
            .UseCommand("mit.party.heart_of_light");

        plan.OnMechanic("p6", "p6_31625_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 你好，近处世界 #1（双T传导交极光）")
            .UseCommand("mit.self.aurora");

        plan.OnMechanic("p6", "p6_33197_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 太阳射线 #1（西格玛后致命魔法死刑交极光抬血）")
            .UseCommand("mit.self.aurora");

        plan.OnMechanic("p6", "p6_33197_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 太阳射线 #1（西格玛后致命魔法死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum");

        plan.OnMechanic("p6", "p6_31490_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P6 太阳射线 #2（双T死刑第二段交星云）")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_31490_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 太阳射线 #2（双T死刑第二段叠铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_32789_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 代码：＊能＊（欧米茄）（致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_33040_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 你好，远处世界 #2（欧米茄期接毒交石之心）")
            .UseCommand("mit.self.heart_of_corundum");

        plan.OnMechanic("p6", "p6_33197_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 太阳射线 #3（欧米茄后致命死刑交极光抬血）")
            .UseCommand("mit.self.aurora");

        plan.OnMechanic("p6", "p6_33197_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 太阳射线 #3（欧米茄后致命死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum");

        plan.OnMechanic("p6", "p6_32626_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P6 盲信（转场前上天前先挂雪仇覆盖AOE）")
            .UseCommand("mit.party.reprisal");
    }
}
