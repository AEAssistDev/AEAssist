using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Sage;

public sealed class P02_P2Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey KrasisKey = new("krasis");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 75395, 82270);

        plan.OnMechanic("p2_49982_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("虚无大冲击转场落地（TankBuster/Low）：预套输血保护主坦接怪")
            .UseCommand("mit.ally.haima");
        plan.OnMechanic("p2_50016_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("暗影阶段四连平A（TankBuster/Low）：若混合就绪则对主坦施放混合增强治疗")
            .Run(InvokeKrasisIfReady);
        plan.OnMechanic("p2_50023_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("恶魔之瞳（TankBuster/Low）：使用白牛清汁单减与回血")
            .UseCommand("mit.ally.taurochole");
    }

    private static void InvokeKrasisIfReady(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (FrameQuery.ActionReadyForExplicitTarget(in frame, KrasisKey))
            ctx.InvokeCommand("mit.ally.krasis");
    }
}
