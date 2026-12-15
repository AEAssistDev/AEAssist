using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.BlackMage;

public sealed class P09_P8WindScript : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p8-wind");

        plan.DeclareFlag("rouletteMitUsed", false);

        plan.AllowBurstWindow("p8-wind", 0, 6782);

        plan.OnMechanic("p8-wind", "p8-wind_11093_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P8 乱序风神·大气爆发（首轮交魔罩自保）")
            .Run(UseManawardOnFirstRoulettePrimal);
    }

    private static void UseManawardOnFirstRoulettePrimal(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (ctx.GetFlag("rouletteMitUsed"))
            return;

        ctx.SetFlag("rouletteMitUsed", true);
        ctx.InvokeCommand("mit.self.manaward");
        ctx.LogInfo("P8 乱序三蛮神首轮使用魔罩自保");
    }
}
