using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Gunbreaker;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.HoldBurstWindow("p6", 6_670, 77_913);
        plan.AllowBurstWindow("p6", 77_913, 92_913);
        plan.AllowBurstWindow("p6", 134_579, 142_579);
        plan.AllowBurstWindow("p6", 197_913, 212_913);
        plan.AllowBurstWindow("p6", 317_913, 332_913);
        plan.AllowBurstWindow("p6", 374_579, 382_579);

        plan.OnMechanic("p6", "p6_19083_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 攻击 #1（开场物理平A交伪装）")
            .UseCommand("mit.self.camouflage")
            .Confirm("camouflage", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_19083_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 攻击 #2（死刑期平A交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_19083_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 攻击 #4（分摊前补极光自保）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_18528_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 污名神判（未来观测α后死刑交铁壁）")
            .UseCommand("mit.self.rampart");

        plan.OnMechanic("p6", "p6_18530_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 连带神判 #1（未来观测α分摊魔法AOE交光之心）")
            .UseCommand("mit.party.heart_of_light");

        plan.OnMechanic("p6", "p6_18579_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 加重诛罚 #1（双T连续死刑前开极光）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_18577_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P6 诛罚 #1（致命魔法死刑交星云）")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_18577_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 诛罚 #1（致命魔法死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_18530_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 连带神判 #2（未来观测β分摊魔法AOE交光之心）")
            .UseCommand("mit.party.heart_of_light");

        plan.OnMechanic("p6", "p6_18579_2", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P6 加重诛罚 #2（致命魔法死刑交铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_18579_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 加重诛罚 #2（致命魔法死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_18577_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 诛罚 #2（致命魔法死刑交极光抬血）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_18580_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 株连 #1（圣典期致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_18579_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 加重诛罚 #3（致命魔法死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_18577_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 诛罚 #3（致命魔法死刑开超火流星无敌吃）")
            .UseCommand("mit.self.superbolide");

        plan.OnMechanic("p6", "p6_18580_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 株连 #2（终盘致命魔法AOE交光之心）")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_19083_10", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 攻击 #10（尾段平A交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
    }
}
