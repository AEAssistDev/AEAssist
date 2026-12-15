using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Gunbreaker;

public sealed class P07_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 10_606, 18_606);
        plan.AllowBurstWindow("p5", 70_606, 85_606);
        plan.AllowBurstWindow("p5", 130_606, 138_606);
        plan.AllowBurstWindow("p5", 190_606, 205_606);
        plan.AllowBurstWindow("p5", 250_606, 258_606);

        plan.OnMechanic("p5", "p5_9964_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 无尽顿悟 #1（开场致命魔法AOE交光之心）")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_9962_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 死亡轮回 #1（开超火流星无敌单吃）")
            .UseCommand("mit.self.superbolide");

        plan.OnMechanic("p5", "p5_9962_1", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("P5 死亡轮回 #1（叠石之心保血线）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_9963_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 死亡轮回 #1 后续段（无敌后补极光抬血）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_9962_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 死亡轮回 #2（致命魔法死刑交铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_9962_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 死亡轮回 #2（致命魔法死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_9963_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 死亡轮回 #2 后续段（交星云减伤）")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_9963_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 死亡轮回 #2 后续段（叠极光自保）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_9964_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 无尽顿悟 #2（致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_9962_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 死亡轮回 #3（魔法死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_9963_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 死亡轮回 #3 后续段（魔法死刑交极光抬血）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_9964_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 无尽顿悟 #4（致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_9962_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 死亡轮回 #4（魔法死刑交铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_9963_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 死亡轮回 #4 后续段（魔法死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
    }
}
