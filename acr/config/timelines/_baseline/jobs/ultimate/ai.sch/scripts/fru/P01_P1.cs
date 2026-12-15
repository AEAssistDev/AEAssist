using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Fru.Scholar;

public sealed class P01_P1Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey ExcogitationKey = new("excogitation");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.OnPhaseEnter("p1").ApplyMutation("mut.heal.off");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 125000, 140000);

        plan.OnMechanic("p1", "p1_40149_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 罪雷（起手高伤分摊交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil")
            .Confirm("sacred-soil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1", "p1_40149_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 罪雷（召唤炽天铺慰藉盾）")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p1", "p1_40168_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 连锁爆印铭刻 #1（致命死刑交深谋远虑之策）")
            .Run(TryExcogitation);
        plan.OnMechanic("p1", "p1_40116_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 平A（死刑后兜底交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p1", "p1_40116_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 雾龙落地平A（死刑交深谋远虑之策）")
            .Run(TryExcogitation);
        plan.OnMechanic("p1", "p1_40170_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 光焰圆光 #1（致命全屏AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p1", "p1_40156_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 罪烈焰（多段魔法分摊交异想的幻光）")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p1", "p1_40142_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 罪雷连击（死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p1", "p1_40170_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 光焰圆光 #2（致命全屏AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p1", "p1_40170_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 光焰圆光 #2（转火跑位开疾风怒涛之计）")
            .UseCommand("mit.party.expedient");
        plan.OnMechanic("p1", "p1_40168_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 连锁爆印铭刻 #2（致命死刑交深谋远虑之策）")
            .Run(TryExcogitation);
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
