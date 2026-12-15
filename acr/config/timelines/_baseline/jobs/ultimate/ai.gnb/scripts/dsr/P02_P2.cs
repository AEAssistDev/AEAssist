using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Gunbreaker;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 46_317, 54_317);
        plan.AllowBurstWindow("p2", 73_845, 88_845);
        plan.AllowBurstWindow("p2", 106_317, 114_317);

        plan.OnMechanic("p2", "p2_26382_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P2 黑暗高跳（麻将连跳交铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_26383_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 黑暗破碎冲 #1（麻将冲锋叠星云）")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_26384_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 黑暗回避跳跃 #2（后半跳交极光抬血）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_26383_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 黑暗破碎冲 #2（后半冲锋交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_26388_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 暴君之瞳 #2（麻将收尾致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_26396_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 追魂炮（致命魔法死刑交极光抬血）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_26396_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 追魂炮（致命魔法死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
    }
}
