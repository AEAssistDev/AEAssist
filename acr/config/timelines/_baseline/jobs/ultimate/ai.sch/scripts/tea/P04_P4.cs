using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Scholar;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.HoldBurstWindow("p4", 8833, 68430);
        plan.AllowBurstWindow("p4", 68430, 83430);

        plan.OnMechanic("p4", "p4_18524_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 一运审判结晶（运动会铺野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4", "p4_18539_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 一运阿尔法之剑（落地前交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4", "p4_19072_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 神罚射线（落地致命死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p4", "p4_19074_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 圣炎（致命死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p4", "p4_18517_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 二运激光战轮（击退开沉稳咏唱防击退）")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p4", "p4_18535_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 二运罪恶感（死刑兜底交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p4", "p4_19025_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 二运净化射线（高伤分摊前召唤炽天铺慰藉盾）")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p4", "p4_19075_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 百万神圣 #1（致命全屏AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4", "p4_19075_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 百万神圣 #1（连击开疾风怒涛之计减伤）")
            .UseCommand("mit.party.expedient");
        plan.OnMechanic("p4", "p4_18812_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 尾段平A（死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p4", "p4_19075_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 百万神圣 #2（致命全屏AOE交异想的幻光）")
            .UseCommand("mit.party.fey_illumination");
    }
}
