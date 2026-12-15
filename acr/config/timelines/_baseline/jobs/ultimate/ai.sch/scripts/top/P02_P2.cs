using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Scholar;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.HoldBurstWindow("p2", 0, 3384);
        plan.AllowBurstWindow("p2", 3384, 18384);
        plan.AllowBurstWindow("p2", 123384, 138384);

        plan.OnMechanic("p2", "p2_32362_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 双体太阳射线 #1（双T死刑交生命回生法）")
            .UseCommand("mit.ally.protraction")
            .Confirm("protraction", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2", "p2_31743_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 运动会后平A（死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p2", "p2_31528_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 盾连击S（死刑单保交生命回生法）")
            .UseCommand("mit.ally.protraction")
            .Confirm("protraction", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2", "p2_31538_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 欧米茄陨石流星（致命多段分摊交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p2", "p2_31524_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 宇宙记忆（双体转场致命AOE交异想的幻光）")
            .UseCommand("mit.party.fey_illumination")
            .Confirm("fey-illumination", timeoutMs: 4000, phaseBound: true);
    }
}
