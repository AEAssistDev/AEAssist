using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Scholar;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.OnPhaseEnter("p1").ApplyMutation("mut.heal.off");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 125000, 135645);

        plan.OnMechanic("p1", "p1_9900_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球（起手致命全屏AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil")
            .Confirm("sacred-soil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1", "p1_9897_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 死刑 #1（高伤死刑交生命回生法）")
            .UseCommand("mit.ally.protraction")
            .Confirm("protraction", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1", "p1_9897_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 死刑 #2（高伤死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p1", "p1_9900_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球 #2（致命全屏AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p1", "p1_9897_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 死刑 #3（致命死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p1", "p1_9900_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球 #3（高伤全屏AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p1", "p1_9897_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 死刑 #4（高伤死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
    }
}
