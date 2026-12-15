using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Scholar;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.HoldBurstWindow("p6", 6670, 77913);
        plan.AllowBurstWindow("p6", 77913, 92913);
        plan.AllowBurstWindow("p6", 197913, 212913);
        plan.AllowBurstWindow("p6", 317913, 332913);

        plan.OnMechanic("p6", "p6_19083_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 行动/静止期间平A（死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p6", "p6_19083_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 未来α前平A（死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p6", "p6_18528_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 未来α污名神判（死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p6", "p6_18530_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 未来α连带神判（全屏AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p6", "p6_18577_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 诛罚 #1（致命死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p6", "p6_18530_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 未来β连带神判（全屏AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p6", "p6_18565_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 未来β正义之跃（多段伤害前召唤炽天铺慰藉盾）")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p6", "p6_18579_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 加重诛罚 #2（致命死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p6", "p6_18577_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 诛罚 #2（致命死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p6", "p6_18580_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 株连 #1（致命全屏AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p6", "p6_18580_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 株连 #1（叠加异想的幻光减魔伤+增疗）")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p6", "p6_18579_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 加重诛罚 #3（致命死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p6", "p6_18580_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 株连 #2（致命全屏AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p6", "p6_18580_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 株连 #2（开启疾风怒涛之计减伤）")
            .UseCommand("mit.party.expedient");
        plan.OnMechanic("p6", "p6_18580_2", TimelineAnchor.Impact, leadMs: 1000, windowMs: 2000)
            .Note("P6 株连 #2（开启炽天附体全队HoT+瞬发盾）")
            .UseCommand("mit.party.seraphism");
        plan.OnMechanic("p6", "p6_19083_10", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 狂暴前平A（死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
    }
}
