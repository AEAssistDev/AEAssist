using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M11S.Samurai;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 65000, 73000);

        plan.OnMechanic("p1_46086_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命物理AOE · 天顶的主宰 (Raidwide/Physical/Lethal) - 牵制")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46086_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("致命物理AOE · 天顶的主宰 (Raidwide/Physical/Lethal) - 天眼通")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46085_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("物理死刑 · 攻击 (TankBuster/Physical/High) - 天眼通")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46107_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("物理AOE · 重打击 (Raidwide/Physical/High) - 天眼通")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
    }
}
