using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.WhiteMage;

public sealed class P04_P4Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey AquaveilKey = new("aquaveil");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4", "p4-end");

        plan.HoldBurstWindow("p4", 0, 446);
        plan.AllowBurstWindow("p4", 446, 15446);

        plan.OnMechanic("p4_25368_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 救世冲击波（多段AOE交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p4_25369_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2500)
            .Note("P4 光翼闪1（高伤死刑交水流幕）")
            .Poll(TryUseAquaveilP4);
        plan.OnMechanic("p4_25369_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 光翼闪3（高伤死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_25316_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 纯洁心灵（致命AOE交节制）")
            .UseCommand("mit.party.temperance");
    }

    private static bool TryUseAquaveilP4(in CombatFrame frame, ITimelineJobContext ctx)
    {
        var state = FrameQuery.Action(frame, AquaveilKey);
        if (state is { CooldownRemainingMs: > 45_000 })
            return true;
        if (state is not { IsUnlocked: true, IsOffCooldown: true })
            return false;
        ctx.InvokeCommand("mit.ally.aquaveil");
        return true;
    }
}
