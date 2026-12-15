using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Paladin;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 32805, 40805);
        plan.AllowBurstWindow("p2", 92805, 107805);

        plan.OnMechanic("p2_18882_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 龙卷风（双体开场高伤AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_18487_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 光子炮（致命全团伤害开神圣幕帘）")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_18497_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 冲击雷（分摊死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_18810_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 攻击（双体物理平A开壁垒）")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_18514_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 地雷爆炸（撞雷高伤交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_18497_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 冲击雷（分摊死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_18496_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 冲击波（水雷全团AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_18811_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 攻击（双体高压平A开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_18497_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 冲击雷（分摊死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_18487_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 光子炮（双体高压死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_18503_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 双重火箭飞拳（致命双人死刑开警戒）")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_18503_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 双重火箭飞拳（致命双人死刑叠圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_18506_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 超级跳跃（物理死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
    }
}
