using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Warrior;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 40381, 55381);
        plan.AllowBurstWindow("p6", 160381, 175381);
        plan.AllowBurstWindow("p6", 218287, 226287);
        plan.HoldBurstWindow("p6", 241126, 245884);

        plan.OnMechanic("p6_32788_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 代码：＊能＊（西格玛致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_31602_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 超能脉冲（西格玛分摊死刑开原初的血气）")
            .UseCommand("mit.self.bloodwhetting");
        plan.OnMechanic("p6_31625_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 你好，近处世界（西格玛传毒开战栗抬血线）")
            .UseCommand("mit.self.thrill");
        plan.OnMechanic("p6_33197_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 太阳射线（西格玛后致命死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_33197_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 太阳射线（西格玛后致命死刑补原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_32789_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 代码：＊能＊（欧米茄致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_31746_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 攻击（欧米茄前平A开复仇）")
            .UseCommand("mit.self.vengeance")
            .Confirm("vengeance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_33040_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 你好，远处世界（欧米茄运动会开原初的血气）")
            .UseCommand("mit.self.bloodwhetting");
        plan.OnMechanic("p6_33197_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 太阳射线（欧米茄后致命死刑开原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_33197_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 太阳射线（欧米茄后致命死刑开死斗硬吃）")
            .UseCommand("mit.self.holmgang");
        plan.OnMechanic("p6_32626_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 盲信（P6转场高伤AOE交摆脱护盾，避开不可选中雪仇）")
            .UseCommand("mit.party.shake_it_off");
    }
}
