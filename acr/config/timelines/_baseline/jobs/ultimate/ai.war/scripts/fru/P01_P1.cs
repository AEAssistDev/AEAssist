using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Fru.Warrior;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 125000, 140000);

        plan.OnMechanic("p1_40116_1", TimelineAnchor.Impact, leadMs: 761, windowMs: 2000)
            .Note("P1 攻击（开场接怪平A开战栗抬血线）")
            .UseCommand("mit.self.thrill")
            .Confirm("thrill-of-battle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40149_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 罪雷（开场引导雷AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40168_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 连锁爆印铭刻（首轮爆印死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40168_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 连锁爆印铭刻（首轮爆印死刑补原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40116_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 攻击（爆印易伤平A死刑开死斗硬吃）")
            .UseCommand("mit.self.holmgang");
        plan.OnMechanic("p1_40169_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 爆印（爆印引爆接雾龙阶段开复仇）")
            .UseCommand("mit.self.vengeance");
        plan.OnMechanic("p1_40116_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 攻击（雾龙落地平A开原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40170_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 光焰圆光（雾龙后致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40142_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 罪雷（高伤引导死刑开战栗抬血线）")
            .UseCommand("mit.self.thrill")
            .Confirm("thrill-of-battle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40168_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 连锁爆印铭刻（二轮爆印死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_40168_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 连锁爆印铭刻（二轮爆印死刑补原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
    }
}
