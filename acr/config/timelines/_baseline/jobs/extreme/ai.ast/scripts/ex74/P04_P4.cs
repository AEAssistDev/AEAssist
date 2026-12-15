using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Astrologian;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 0, 10088);

        plan.OnMechanic("p4_45707_1", TimelineAnchor.Impact, leadMs: 5000, windowMs: 2000)
            .Note("脱轨捶打 (Raidwide/High) · 中间学派盾疗团减")
            .UseCommand("mit.party.neutral_sect")
            .Confirm("neutral-sect", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_45716_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("死刑平A (TankBuster/Low) · 天星交错单保")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_45715_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Lethal) · 耀星威光单保")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
    }
}
