using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.Dancer;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 25000);
        plan.AllowBurstWindow("p1", 65000, 73000);

        plan.OnMechanic("p1_46538_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("火浪回切 · 魔法全屏高伤 → 守卫之桑巴")
            .UseCommand("mit.party.shield_samba")
            .Confirm("shield-samba", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46520_1", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("斗志昂扬 · 魔法全屏中伤 → 治疗之华尔兹")
            .UseCommand("mit.party.curing_waltz");
    }
}
