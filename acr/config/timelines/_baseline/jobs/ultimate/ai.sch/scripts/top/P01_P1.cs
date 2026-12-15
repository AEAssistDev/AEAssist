using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Scholar;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1", "p1-end");

        plan.OnPhaseEnter("p1").ApplyMutation("mut.heal.off");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.HoldBurstWindow("p1-end", 0, 3384);
        plan.AllowBurstWindow("p1-end", 3384, 4586);

        plan.OnMechanic("p1", "p1_31498_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 接线冲击波 #1（死刑单保交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p1", "p1_31498_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 接线冲击波 #2（死刑交生命回生法）")
            .UseCommand("mit.ally.protraction")
            .Confirm("protraction", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1", "p1_31503_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 全能之主大功率波动炮 #1（跑位前召唤炽天铺慰藉盾）")
            .UseCommand("mit.party.seraph")
            .Confirm("summon-seraph", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1", "p1_31503_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 全能之主大功率波动炮 #1（开疾风怒涛之计减伤+加速）")
            .UseCommand("mit.party.expedient")
            .Confirm("expedient", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1", "p1_31503_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 全能之主大功率波动炮 #2（落地阶段铺野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p1", "p1_31504_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 扩散波动炮 #2（尾段死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
    }
}
