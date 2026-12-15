using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Warrior;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.HoldBurstWindow("p2", 0, 3384);
        plan.AllowBurstWindow("p2", 3384, 18384);
        plan.AllowBurstWindow("p2", 123384, 138384);

        plan.OnMechanic("p2_32362_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 太阳射线（开场双T致命死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_32362_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 太阳射线（开场双T致命死刑叠复仇）")
            .UseCommand("mit.self.vengeance");
        plan.OnMechanic("p2_31534_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 能量放出（一运运动会前开战栗抬血线）")
            .UseCommand("mit.self.thrill");
        plan.OnMechanic("p2_31743_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 攻击（落地双T平A开原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_31528_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 盾连击S（二运前死刑开原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_31538_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 欧米茄陨石流星（连击分摊致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_31524_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 宇宙记忆（二运收尾致命AOE交摆脱护盾）")
            .UseCommand("mit.party.shake_it_off")
            .Confirm("shake-it-off", timeoutMs: 4000, phaseBound: true);
    }
}
