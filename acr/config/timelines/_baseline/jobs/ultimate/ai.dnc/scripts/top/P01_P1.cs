using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Dancer;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1", "p1-end");

        plan.AllowBurstWindow("p1", 5000, 25000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.HoldBurstWindow("p1-end", 0, 3384);
        plan.AllowBurstWindow("p1-end", 3384, 4586);

        plan.OnMechanic("p1_31503_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 大功率波动炮P（全塔阶段高伤AOE交防守之桑巴）")
            .UseCommand("mit.party.shield_samba");
        plan.OnMechanic("p1_31505_2", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("P1 波动炮P（尾段点名多段交治疗之华尔兹抬血）")
            .UseCommand("mit.party.curing_waltz");
    }
}
