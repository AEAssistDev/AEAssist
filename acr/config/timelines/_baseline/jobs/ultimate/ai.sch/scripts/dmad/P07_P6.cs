using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Scholar;

public sealed class P07_P6Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey ExcogitationKey = new("excogitation");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 10607, 17636);
        plan.AllowBurstWindow("p6", 130607, 145607);
        plan.AllowBurstWindow("p6", 250607, 265607);

        plan.OnMechanic("p6", "p6_47937_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 开场多段AOE（交异想的幻光增疗减魔伤）")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p6", "p6_50771_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 魔击 #1（致命死刑交深谋远虑之策）")
            .Run(TryExcogitation);
        plan.OnMechanic("p6", "p6_47951_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 中段多段AOE（召唤炽天铺慰藉盾）")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p6", "p6_47954_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 致命连击死刑 #1（交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p6", "p6_47937_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 多段AOE #2（交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p6", "p6_50771_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 魔击 #3（致命死刑交深谋远虑之策）")
            .Run(TryExcogitation);
        plan.OnMechanic("p6", "p6_47955_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 致命连击死刑 #2（交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p6", "p6_50771_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 魔击 #4（致命死刑交深谋远虑之策）")
            .Run(TryExcogitation);
        plan.OnMechanic("p6", "p6_47925_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 末段究极连发 #1（召唤炽天铺慰藉盾）")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p6", "p6_47929_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 末段究极连发 #2（交异想的幻光）")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p6", "p6_47926_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 末段究极连发 #3（交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p6", "p6_47929_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 末段究极连发 #4（开炽天附体全队HoT+瞬发盾）")
            .UseCommand("mit.party.seraphism");
        plan.OnMechanic("p6", "p6_47926_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 末段究极连发 #5（开疾风怒涛之计减伤收尾）")
            .UseCommand("mit.party.expedient");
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
