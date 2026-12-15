using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Dancer;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 25000);
        plan.AllowBurstWindow("p1", 65000, 67148);

        plan.OnMechanic("p1_45670_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("超增压急行（击退/中等）· 亲疏自行")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45680_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("无控急行（全屏AOE/致死）· 防守之桑巴")
            .UseCommand("mit.party.shield_samba")
            .Confirm("shield-samba", timeoutMs: 4000, phaseBound: true);
    }
}
