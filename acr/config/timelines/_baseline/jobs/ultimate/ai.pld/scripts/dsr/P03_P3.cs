using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Paladin;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 49682, 57682);
        plan.HoldBurstWindow("p3", 64618, 84311);

        plan.OnMechanic("p3_26811_1", TimelineAnchor.Impact, leadMs: 1114, windowMs: 2000)
            .Note("P3 攻击（双龙眼开场高伤死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_26810_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 苦闷怒嚎（开场全屏高伤AOE开神圣幕帘）")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_26811_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 攻击（双龙眼平A高压段开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_26817_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 核爆灾祸（撞球全团高伤AOE交雪仇，兼顾耀星）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_26820_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 幻象冲（第一发拉线死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_26811_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 攻击（物理平A开壁垒）")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_26820_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 幻象冲（第三发拉线死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
    }
}
