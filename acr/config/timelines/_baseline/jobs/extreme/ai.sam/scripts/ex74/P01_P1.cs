using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Samurai;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 65000, 67148);

        plan.OnMechanic("p1_45716_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("常规魔法攻击 (TankBuster/Low) - 天眼通自保并攒剑气")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45670_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("超增压急行 (Knockback/Physical/Medium) - 亲疏自行防击退")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45716_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("常规魔法攻击 (TankBuster/Low) - 天眼通自保")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45680_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("无控急行 (Raidwide/Physical/Lethal) - 牵制物理团减")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
    }
}
