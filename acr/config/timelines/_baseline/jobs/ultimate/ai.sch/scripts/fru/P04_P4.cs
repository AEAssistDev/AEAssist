using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Fru.Scholar;

public sealed class P04_P4Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey ExcogitationKey = new("excogitation");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4", "p4-end");

        plan.AllowBurstWindow("p4", 11808, 26808);
        plan.HoldBurstWindow("p4", 104891, 153733);
        plan.AllowBurstWindow("p4", 153733, 160516);
        plan.AllowBurstWindow("p4-end", 0, 8217);

        plan.OnMechanic("p4", "p4_40174_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 忘却的此岸（双体开场AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4", "p4_40239_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 光与暗的龙诗（致命全屏AOE交异想的幻光）")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p4", "p4_40284_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 真夜舞蹈 #1（致命死刑交深谋远虑之策）")
            .Run(TryExcogitation);
        plan.OnMechanic("p4", "p4_40285_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 真夜舞蹈 #2（致命死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p4", "p4_40250_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 无尽顿悟 #1（分摊AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4", "p4_40298_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 时间结晶（大运动会开炽天附体全队HoT+瞬发盾）")
            .UseCommand("mit.party.seraphism");
        plan.OnMechanic("p4", "p4_40280_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 黑暗暴风（时间结晶跑位开疾风怒涛之计）")
            .UseCommand("mit.party.expedient");
        plan.OnMechanic("p4", "p4_40241_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 圣龙气息（撞头死刑交深谋远虑之策）")
            .Run(TryExcogitation);
        plan.OnMechanic("p4", "p4_40289_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 碎灵一击（死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p4", "p4_40229_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P4 神圣之翼（击退开沉稳咏唱防击退）")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p4", "p4_40332_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 神圣之翼（落地前召唤炽天铺慰藉盾）")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p4", "p4_40250_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 无尽顿悟 #2（压血收尾AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
    }

    private static void TryExcogitation(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.JobGauge?.Scholar is { Aetherflow: > 0 }
            && FrameQuery.Action(in frame, ExcogitationKey) is { Availability: Availability.Available, IsUnlocked: true, ResolvedId: > 0, IsUsable: true } state
            && (state.CooldownRemainingMs ?? 0) <= 0)
        {
            ctx.InvokeCommand("mit.ally.excogitation");
        }
    }
}
