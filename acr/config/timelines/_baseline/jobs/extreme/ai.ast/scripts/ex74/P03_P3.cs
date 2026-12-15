using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Astrologian;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.HoldBurstWindow("p3", 28344, 34163);
        plan.AllowBurstWindow("p3", 34163, 54163);
        plan.AllowBurstWindow("p3", 154163, 164075);

        plan.OnMechanic("p3_45715_1", TimelineAnchor.Impact, leadMs: 450, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Lethal) · 耀星威光单保（兼容分支入口）")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45680_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("无控急行 (Raidwide/Lethal) · 命运之轮团减")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45715_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Lethal) · 天星交错单保")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45693_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("以太射线 (TankBuster/Low) · 耀星威光单保")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45645_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("无尽狂奔 (Raidwide/Lethal) · 命运之轮团减")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45716_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("死刑平A (TankBuster/Medium) · 天星交错单保")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45715_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Lethal) · 耀星威光单保")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
    }
}
