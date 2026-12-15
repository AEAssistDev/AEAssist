using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Paladin;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2", "fire-end");

        plan.HoldBurstWindow("p2", 0, 13525);
        plan.AllowBurstWindow("p2", 13525, 28525);
        plan.AllowBurstWindow("p2", 52656, 60656);

        plan.OnMechanic("p2_11095_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 火神爆裂（击退前开亲疏自行）")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_11094_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 烈焰焚烧（第一段死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_11094_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 烈焰焚烧（第二段死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_11289_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 火狱之锁（连线伤害交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_11099_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 灼热咆哮（支援搭档交干预）")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p2_11096_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 火狱之炎（全团分摊连击开武装戍卫）")
            .UseCommand("mit.party.passage_of_arms")
            .Confirm("passage-of-arms", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_11102_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 地狱之火炎（觉醒致命全屏AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_11099_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 灼热咆哮（死刑点名交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p2_11099_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 灼热咆哮（收尾点名交圣盾阵）")
            .UseCommand("mit.self.sheltron");
    }
}
