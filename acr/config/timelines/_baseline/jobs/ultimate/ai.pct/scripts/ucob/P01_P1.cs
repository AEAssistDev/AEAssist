using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Pictomancer;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 25000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.AllowBurstWindow("p1", 125000, 135645);

        plan.OnMechanic("p1_9900_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球#1（全团魔法高伤，交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p1_9900_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球#2（全团致命魔法分摊，交坦培拉涂层扩散团盾）")
            .UseCommand("mit.party.tempera_grassa");
    }
}
