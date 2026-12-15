using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Scholar;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.OnPhaseEnter("p1").ApplyMutation("mut.heal.off");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.HoldBurstWindow("p1", 101891, 152528);
        plan.AllowBurstWindow("p1", 152528, 167528);

        plan.OnMechanic("p1", "p1_25531_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 开场平A（死刑单保交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p1", "p1_25541_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 阿斯卡隆之威 #1（死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p1", "p1_25565_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 雷枪穿天（分摊跑位交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p1", "p1_25551_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 邪龙魔炎（全屏魔法AOE交异想的幻光）")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p1", "p1_25542_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 古代爆震（落地致命AOE召唤炽天铺慰藉盾）")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p1", "p1_25543_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 天踵（致命换T死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p1", "p1_25541_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 阿斯卡隆之威 #2（死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p1", "p1_25571_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 圣杖神圣裂斩（分摊跑位交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p1", "p1_25571_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 圣杖神圣裂斩（叠加疾风怒涛之计跑位减伤）")
            .UseCommand("mit.party.expedient");
        plan.OnMechanic("p1", "p1_25577_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P1 圣杖神圣彗星（击退前开沉稳咏唱防击退）")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p1", "p1_25534_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 万物终结（致命全屏AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p1", "p1_26377_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 灭绝之诗（转P2致命魔法AOE交异想的幻光）")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p1", "p1_26416_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 尾段平A（死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
    }
}
