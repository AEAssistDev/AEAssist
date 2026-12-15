using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Sage;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2", "fire-end");

        plan.HoldBurstWindow("p2", 0, 13525);
        plan.AllowBurstWindow("p2", 13525, 33525);

        plan.OnMechanic("p2_11102_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 地狱之火炎（开场高伤AOE交智慧之爱）")
            .UseCommand("mit.party.philosophia")
            .Confirm("philosophia", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_11095_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 火神爆裂（击退前开沉稳咏唱）")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p2_11094_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 烈焰焚烧（连续换坦死刑交输血，紧轴 CD 中改交智慧神佑）")
            .Run(TryMitigateP2Flame);
        plan.OnMechanic("p2_11289_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 火狱之锁（连线单坦交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p2_11096_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 火狱之炎（连续分摊交泛输血）")
            .UseCommand("mit.party.panhaima")
            .Confirm("panhaima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_11102_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 地狱之火炎（觉醒致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
    }

    private static readonly ActionCatalogKey ActionHaima = new("haima");
    private static readonly ActionCatalogKey ActionKrasis = new("krasis");

    private static void TryMitigateP2Flame(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (FrameQuery.Action(in frame, ActionHaima) is { Availability: Availability.Available, IsUnlocked: true, IsOffCooldown: true })
        {
            ctx.InvokeCommand("mit.ally.haima");
            return;
        }

        if (FrameQuery.Action(in frame, ActionKrasis) is { Availability: Availability.Available, IsUnlocked: true, IsOffCooldown: true })
            ctx.InvokeCommand("mit.ally.krasis");
    }
}
