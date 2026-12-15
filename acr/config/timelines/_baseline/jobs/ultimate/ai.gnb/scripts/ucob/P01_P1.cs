using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Gunbreaker;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5_000, 20_000);
        plan.AllowBurstWindow("p1", 65_000, 73_000);
        plan.AllowBurstWindow("p1", 125_000, 135_645);

        plan.OnMechanic("p1", "p1_9896_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 垂直下落（物理死刑交伪装）")
            .UseCommand("mit.self.camouflage")
            .Confirm("camouflage", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_9900_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球 #1（分摊AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_9897_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 死刑 #1（换T物理死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_9901_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 液体地狱 #1（点名引导交极光）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_9897_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 死刑 #2（换T物理死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_9900_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球 #2（分摊AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_9897_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 死刑 #3（致命物理死刑交伪装）")
            .UseCommand("mit.self.camouflage")
            .Confirm("camouflage", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_9897_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 死刑 #3（致命物理死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_9896_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 垂直下落 #2（高伤死刑交铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_9900_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球 #3（魔法分摊交光之心）")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
    }
}
