using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Paladin;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.OnMechanic("p3_18529_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 重罚神判（时间停止期死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_18539_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 阿尔法之剑（时间停止期高伤连击开神圣幕帘）")
            .UseCommand("mit.party.divine_veil");
        plan.OnMechanic("p3_18540_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 大火炎放射（时间停止期支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p3_19072_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 神罚射线（致命魔法死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_19072_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 神罚射线（致命魔法死刑叠圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_18812_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 攻击（支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p3_19074_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 圣炎（致命魔法死刑开神圣领域无敌单吃）")
            .UseCommand("mit.self.hallowed_ground");
        plan.OnMechanic("p3_18812_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 攻击（高伤物理平A交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_18812_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 攻击（收尾高伤平A支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
    }
}
