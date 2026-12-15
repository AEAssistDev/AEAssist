using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Pictomancer;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 32805, 40805);
        plan.AllowBurstWindow("p2", 92805, 112805);

        plan.OnMechanic("p2_18487_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 光子炮（全团致命魔法分摊连击，交昏乱）")
            .UseCommand("mit.party.addle")
            .Confirm("addle", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_18882_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 龙卷风#2（全团高伤AOE，交坦培拉扩散团盾）")
            .UseCommand("mit.party.tempera_grassa");
    }
}
