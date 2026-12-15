using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Scholar;

public sealed class P05_P4Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey ExcogitationKey = new("excogitation");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 73898, 88898);
        plan.AllowBurstWindow("p4", 193898, 208898);

        plan.OnMechanic("p4", "p4_47858_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 开场全屏AOE（交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4", "p4_47884_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 死刑 #1（双体死刑交深谋远虑之策）")
            .Run(TryExcogitation);
        plan.OnMechanic("p4", "p4_47884_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 死刑 #2（双体死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p4", "p4_47864_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 致命多段分摊 #1（交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4", "p4_47844_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 多段AOE（跑位阶段开疾风怒涛之计）")
            .UseCommand("mit.party.expedient");
        plan.OnMechanic("p4", "p4_47884_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 死刑 #3（交深谋远虑之策）")
            .Run(TryExcogitation);
        plan.OnMechanic("p4", "p4_47866_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 中段连续AOE（交异想的幻光增疗减魔伤）")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p4", "p4_47850_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 致命全屏AOE（交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4", "p4_47884_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 死刑 #7（交深谋远虑之策）")
            .Run(TryExcogitation);
        plan.OnMechanic("p4", "p4_47884_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 死刑 #8（交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p4", "p4_47866_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 后段连续AOE（召唤炽天铺慰藉盾）")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p4", "p4_47868_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 致命多段伤害 #2（交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4", "p4_49746_19", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 平A单保（交深谋远虑之策）")
            .Run(TryExcogitation);
        plan.OnMechanic("p4", "p4_47868_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 致命多段伤害 #4（交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4", "p4_47868_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 尾段死刑（交深谋远虑之策）")
            .Run(TryExcogitation);
        plan.OnMechanic("p4", "p4_47875_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 尾段致命全屏AOE（交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4", "p4_47856_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 尾段联合死刑（交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p4", "p4_47856_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 尾段致命全屏AOE（交异想的幻光）")
            .UseCommand("mit.party.fey_illumination");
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
