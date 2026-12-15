using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Samurai;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.HoldBurstWindow("p3", 28344, 34163);
        plan.AllowBurstWindow("p3", 34163, 49163);
        plan.AllowBurstWindow("p3", 91778, 99778);
        plan.AllowBurstWindow("p3", 154163, 164075);

        plan.OnMechanic("p3_45715_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Magical/Lethal) - 天眼通自保")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45680_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("无控急行 (Raidwide/Physical/Lethal) - 牵制冷却中，天眼通自保")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45715_2", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Magical/Lethal) - 天眼通自保")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45693_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("以太射线 (TankBuster/Magical/Low) - 天眼通自保")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45645_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("无尽狂奔 (Raidwide/Physical/Lethal) - 牵制物理团减")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45645_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("无尽狂奔 (Raidwide/Physical/Lethal) - 天眼通自保并攒剑气")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45699_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("冲击波 (Raidwide/Magical/High) - 天眼通自保")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
    }
}
