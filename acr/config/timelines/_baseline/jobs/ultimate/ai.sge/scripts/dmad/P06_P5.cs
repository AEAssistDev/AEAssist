using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Sage;

public sealed class P06_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5", "p5-end");

        plan.HoldBurstWindow("p5", 7974, 17605);
        plan.AllowBurstWindow("p5", 17605, 37605);
        plan.AllowBurstWindow("p5-end", 10607, 17636);

        plan.OnMechanic("p5_49746_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 攻击（合体开场普攻死刑：蛇胆充足交白牛清汁，否则改交智慧神佑）")
            .Run(TryMitigateP5Opener);
        plan.OnMechanic("p5_47892_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 群体AOE（第1次合体致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p5_47904_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 群体AOE（合体连发致命AOE交整体论）")
            .UseCommand("mit.party.holos")
            .Confirm("holos", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_47892_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 群体AOE（第2次合体致命AOE交智慧之爱覆盖后续连击）")
            .UseCommand("mit.party.philosophia")
            .Confirm("philosophia", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_49746_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 攻击（中段普攻死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p5_49738_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 扑腾腾究极（第1次究极致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p5_49738_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 扑腾腾究极（第2次究极致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
    }

    private static readonly ActionCatalogKey ActionTaurochole = new("taurochole");
    private static readonly ActionCatalogKey ActionKrasis = new("krasis");

    private static void TryMitigateP5Opener(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (FrameQuery.Action(in frame, ActionTaurochole) is
            {
                Availability: Availability.Available,
                IsUnlocked: true,
                IsOffCooldown: true,
                IsResourceSufficient: not false,
            })
        {
            ctx.InvokeCommand("mit.ally.taurochole");
            return;
        }

        if (FrameQuery.Action(in frame, ActionKrasis) is { Availability: Availability.Available, IsUnlocked: true, IsOffCooldown: true })
            ctx.InvokeCommand("mit.ally.krasis");
    }
}
