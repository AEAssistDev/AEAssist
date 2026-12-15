using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Machinist;

public sealed class P04_P2EndScript : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2-end");

        plan.OnMechanic("p2-end_9939_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 灵灾之焰（巴哈姆特转场致命AOE交策动）")
            .UseCommand("mit.party.tactician");

        plan.OnMechanic("p2-end_9940_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 核爆吐息（落地顺劈死刑交武装解除）")
            .UseCommand("mit.party.dismantle")
            .Confirm("dismantle", timeoutMs: 4000, phaseBound: true);
    }
}
