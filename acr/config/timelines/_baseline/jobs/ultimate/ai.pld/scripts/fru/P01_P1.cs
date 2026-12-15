using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Fru.Paladin;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 125000, 140000);

        plan.OnMechanic("p1_40116_1", TimelineAnchor.Impact, leadMs: 761, windowMs: 2000)
            .Note("P1 攻击（起手平A，忠义就绪即交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_40149_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 罪雷（第一轮雷电全团分摊交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40168_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 连锁爆印铭刻（第一轮致命死刑开警戒）")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40168_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 连锁爆印铭刻（第一轮致命死刑叠圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_40116_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 攻击（双T物理死刑平A开壁垒）")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40116_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 攻击（双T死刑平A开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40169_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 爆印（激光引导后死刑开神圣领域无敌吃）")
            .UseCommand("mit.self.hallowed_ground");
        plan.OnMechanic("p1_40170_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 光焰圆光（第一轮全屏致命AOE开神圣幕帘）")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40142_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 罪雷（点名高压死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_40170_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 光焰圆光（第二轮全屏致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40168_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 连锁爆印铭刻（第二轮致命死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40168_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 连锁爆印铭刻（第二轮致命死刑叠圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_40116_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 攻击（支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p1_40116_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 攻击（狂暴前物理死刑平A交圣盾阵）")
            .UseCommand("mit.self.sheltron");
    }
}
