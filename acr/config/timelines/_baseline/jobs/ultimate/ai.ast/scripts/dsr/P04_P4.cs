using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Astrologian;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4", "p4-end");

        plan.HoldBurstWindow("p4", 0, 446);
        plan.AllowBurstWindow("p4", 446, 20446);

        plan.OnMechanic("p4_25369_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 苍穹骑士团·光翼闪（第一发死刑交擢升）")
            .Run(TryExaltation);

        plan.OnMechanic("p4_25369_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 苍穹骑士团·光翼闪（第三发死刑交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_25316_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 纯洁心灵（全屏致命AOE交命运之轮）")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
    }

    private static readonly ActionCatalogKey ExaltationKey = new("exaltation");

    private static void TryExaltation(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (FrameQuery.ActionReadyForExplicitTarget(in frame, ExaltationKey))
            ctx.InvokeCommand("mit.ally.exaltation");
    }
}
