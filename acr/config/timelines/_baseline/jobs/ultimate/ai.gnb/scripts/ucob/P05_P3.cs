using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Gunbreaker;

public sealed class P05_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 32_347, 40_347);
        plan.AllowBurstWindow("p3", 92_347, 100_976);
        plan.AllowBurstWindow("p3", 212_347, 227_347);

        plan.OnMechanic("p3", "p3_9941_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P3 夷为平地 #1（致命死刑交星云）")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9941_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 夷为平地 #1（致命死刑叠铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9941_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 夷为平地 #2（致命死刑交极光）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9941_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 夷为平地 #2（致命死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9942_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 十亿核爆 #1（进军后致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal");

        plan.OnMechanic("p3", "p3_9940_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 核爆吐息 #2（魔法死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9918_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 凶鸟冲（落地后死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum");

        plan.OnMechanic("p3", "p3_9943_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 风暴之翼 #2（死刑交铁壁）")
            .UseCommand("mit.self.rampart");

        plan.OnMechanic("p3", "p3_9942_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 十亿核爆 #2（黑炎后致命魔法AOE交光之心）")
            .UseCommand("mit.party.heart_of_light");

        plan.OnMechanic("p3", "p3_9940_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 核爆吐息 #3（魔法死刑交星云）")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9941_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 夷为平地 #3（致命物理死刑交伪装）")
            .UseCommand("mit.self.camouflage")
            .Confirm("camouflage", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9941_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 夷为平地 #3（致命物理死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9940_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 核爆吐息 #4（魔法死刑交极光）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9942_3", TimelineAnchor.Impact, leadMs: 5500, windowMs: 2000)
            .Note("P3 十亿核爆 #3（天地后火球接十亿核爆，提前交雪仇双覆盖）")
            .UseCommand("mit.party.reprisal");

        plan.OnMechanic("p3", "p3_9940_5", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 核爆吐息 #5（魔法死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9942_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 十亿核爆 #4（连击后致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9941_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 夷为平地 #4（致命物理死刑交伪装）")
            .UseCommand("mit.self.camouflage")
            .Confirm("camouflage", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9941_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 夷为平地 #4（致命物理死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9940_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 核爆吐息 #6（魔法死刑交铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
    }
}
