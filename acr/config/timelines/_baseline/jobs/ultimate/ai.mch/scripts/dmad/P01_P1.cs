using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Machinist;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5_000, 20_000);
        plan.AllowBurstWindow("p1", 125_000, 140_000);

        plan.OnMechanic("p1", "p1_50179_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 恶狠狠毁荡 #1（开场高伤死刑交武装解除）")
            .UseCommand("mit.party.dismantle")
            .Confirm("dismantle", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_47786_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 爆炸 #1（致命多段全屏机制交策动）")
            .UseCommand("mit.party.tactician")
            .Confirm("tactician", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_49739_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 超驱动 #2（高伤死刑交武装解除）")
            .UseCommand("mit.party.dismantle");
    }
}
