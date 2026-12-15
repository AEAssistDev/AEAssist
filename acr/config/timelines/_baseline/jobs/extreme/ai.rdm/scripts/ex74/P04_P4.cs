using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.RedMage;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 0, 10088);
        plan.AllowBurstWindow("p4", 47703, 55703);

        plan.OnMechanic("p4_45714_1", TimelineAnchor.Impact, leadMs: 5000, windowMs: 2000)
            .Note("重雷 (魔法连续伤害/低伤 · 抗魔振奋)")
            .UseCommand("mit.party.magick_barrier")
            .Confirm("magick-barrier", timeoutMs: 4000, phaseBound: true);
    }
}
