using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Scholar;

public sealed class P07_P6Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey ProtractionKey = new("protraction");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 31927, 46927);
        plan.AllowBurstWindow("p6", 151927, 166927);

        plan.OnMechanic("p6", "p6_27970_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 无尽轮回 #1（双龙致命分摊AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p6", "p6_27972_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 无尽轮回 #1（叠加异想的幻光减魔伤+增疗）")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p6", "p6_27946_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 真龙爪击 #2（双龙平A死刑交生命回生法）")
            .Run(TryProtractionIfReady);
        plan.OnMechanic("p6", "p6_27974_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 死亡轮回（冰火线后AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p6", "p6_27965_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 交错吐息（双龙死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p6", "p6_27970_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 无尽轮回 #2（致命分摊AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p6", "p6_27972_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 无尽轮回 #2（召唤炽天铺慰藉盾）")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p6", "p6_27945_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 神圣之羽 #2（致命死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p6", "p6_27953_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 灭杀的誓言 #3（换毒死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p6", "p6_27967_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 圣力俯冲（双龙俯冲致命AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p6", "p6_26810_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 苦闷怒嚎（尼德霍格全屏AOE交异想的幻光）")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p6", "p6_29156_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 冲击波（接P7前AOE开炽天附体HoT）")
            .UseCommand("mit.party.seraphism");
        plan.OnMechanic("p6", "p6_29752_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 异史终结（双龙转P7致命AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
    }

    private static void TryProtractionIfReady(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (FrameQuery.Action(in frame, ProtractionKey) is { Availability: Availability.Available, IsUnlocked: true, ResolvedId: > 0, IsUsable: true } state
            && (state.CooldownRemainingMs ?? 0) <= 0)
        {
            ctx.InvokeCommand("mit.ally.protraction");
        }
    }
}
