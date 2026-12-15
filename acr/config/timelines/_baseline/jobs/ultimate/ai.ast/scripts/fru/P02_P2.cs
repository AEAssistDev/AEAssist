using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Fru.Astrologian;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 76547, 96547);
        plan.HoldBurstWindow("p2", 179036, 204787);
        plan.AllowBurstWindow("p2", 204787, 224787);

        plan.OnMechanic("p2_40191_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 霜之篡位者·四剑斩（开场第一刀死刑交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_40192_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 四剑斩（换T第二刀致命死刑交天星交错第二层）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_40197_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 钻石星尘（全屏致命AOE交命运之轮）")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_40185_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 钻星·闪光护甲（上天期间单目标死刑交天星交错）")
            .UseCommand("mit.ally.celestial_intersection");

        plan.OnMechanic("p2_40211_1", TimelineAnchor.Impact, leadMs: 5000, windowMs: 2000)
            .Note("P2 神圣射线（钻星落地分摊致命AOE交中间学派）")
            .UseCommand("mit.party.neutral_sect")
            .Confirm("neutral-sect", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_40176_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 镜中奇遇前平A死刑（交擢升）")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_40176_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 光之失控前平A死刑（交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_40212_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 光之失控（全屏致命AOE交命运之轮）")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_40176_8", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 光爆落地前平A死刑（交擢升）")
            .UseCommand("mit.ally.exaltation");

        plan.OnMechanic("p2_40176_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 光爆落地后平A死刑（交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_40333_1", TimelineAnchor.Impact, leadMs: 4000, windowMs: 3000)
            .Note("P2 绝对零度（转场永劫冰晶致命AOE交大宇宙）")
            .Poll(TryMacrocosmos);

        plan.OnMechanic("p2_40257_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 永劫冰晶·严冬射线（打冰期间死刑交擢升）")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_40226_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 融合光波（转P3致命全屏AOE交命运之轮）")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
    }

    private static readonly ActionCatalogKey MacrocosmosKey = new("macrocosmos");
    private const uint MacrocosmosStatusId = 2718u;

    private static bool TryMacrocosmos(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.AoeDisabled
            || FrameQuery.HasOwnedStatus(in frame, MacrocosmosStatusId)
            || !FrameQuery.ActionReadyForExplicitTarget(in frame, MacrocosmosKey))
        {
            return false;
        }

        ctx.InvokeCommand("mit.party.macrocosmos");
        return true;
    }
}
