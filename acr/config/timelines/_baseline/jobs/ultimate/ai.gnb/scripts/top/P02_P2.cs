using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Gunbreaker;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.HoldBurstWindow("p2", 0, 3_384);
        plan.AllowBurstWindow("p2", 3_384, 18_384);
        plan.AllowBurstWindow("p2", 123_384, 138_384);

        plan.OnMechanic("p2", "p2_32362_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 太阳射线 #1（双T死刑开超火流星无敌）")
            .UseCommand("mit.self.superbolide");

        plan.OnMechanic("p2", "p2_31742_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 攻击 #1（双BOSS平A死刑交铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_31742_2", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P2 攻击 #2（一运后双BOSS平A交星云）")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_31743_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 攻击 #2（一运后双BOSS平A交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_31528_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 盾连击S（二运盾连击交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_31538_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 欧米茄陨石流星（狂暴前连击AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_31524_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 宇宙记忆（转场前致命魔法AOE交光之心）")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
    }
}
