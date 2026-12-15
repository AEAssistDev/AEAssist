using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Machinist;

public sealed class P06_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 82_612, 93_849);
        plan.AllowBurstWindow("p4", 202_612, 217_612);

        plan.OnMechanic("p4_9906_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 旋风冲（八重奏击退前开亲疏自行）")
            .UseCommand("util.anti_kb");

        plan.OnMechanic("p4_9914_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 百万核爆（双体复活全屏AOE交策动）")
            .UseCommand("mit.party.tactician")
            .Confirm("tactician", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_9897_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 死刑（双体阶段合击死刑交武装解除）")
            .UseCommand("mit.party.dismantle")
            .Confirm("dismantle", timeoutMs: 4000, phaseBound: true);
    }
}
