using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Dancer;

public sealed class P04_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3", "p3-end");

        plan.AllowBurstWindow("p3", 0, 4071);
        plan.AllowBurstWindow("p3", 41977, 49977);
        plan.AllowBurstWindow("p3", 104071, 124071);

        plan.OnMechanic("p3_31575_2", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("P3 严重错误：上溢（HW二轮炸线后交治疗之华尔兹抬血）")
            .UseCommand("mit.party.curing_waltz");
        plan.OnMechanic("p3_31588_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 严重错误（HW全屏致命AOE交防守之桑巴）")
            .UseCommand("mit.party.shield_samba");
    }
}
