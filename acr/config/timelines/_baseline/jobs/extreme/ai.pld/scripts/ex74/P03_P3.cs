using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Paladin;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.HoldBurstWindow("p3", 28344, 34163);
        plan.AllowBurstWindow("p3", 34163, 49163);
        plan.AllowBurstWindow("p3", 91778, 99778);
        plan.AllowBurstWindow("p3", 154163, 164075);

        plan.OnMechanic("p3_45715_1", TimelineAnchor.Impact, leadMs: 450, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Lethal) · 守护者大减伤")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45715_1", TimelineAnchor.Impact, leadMs: 450, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Lethal) · 圣盾阵叠加自保")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_45716_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("高频伤害 b294 (TankBuster/Low) · 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p3_45716_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("高频伤害 b294 (TankBuster/Medium) · 圣盾阵自保")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_45680_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("无控急行 (Raidwide/Lethal) · 雪仇团减")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45716_3", TimelineAnchor.Impact, leadMs: 1000, windowMs: 2000)
            .Note("上天后高频伤害 b294 (TankBuster/Medium) · 圣盾阵自保")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_45715_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Lethal) · 铁壁长减伤")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45715_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Lethal) · 圣盾阵叠加自保")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_45716_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("高频伤害 b294 (TankBuster/Medium) · 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p3_45693_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("以太射线 (TankBuster/Low) · 圣盾阵自保")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_45645_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("无尽狂奔 (Raidwide/Lethal) · 神圣幕帘全队护盾")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45716_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("高频伤害 b294 (TankBuster/Medium) · 圣盾阵自保")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_45716_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("高频伤害 b294 (TankBuster/Low) · 铁壁覆盖连续伤害")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45699_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("冲击波 (Raidwide/High) · 雪仇团减")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45715_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Lethal) · 守护者大减伤")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45715_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("雷电爆发 (TankBuster/Lethal) · 圣盾阵叠加自保")
            .UseCommand("mit.self.sheltron");
    }
}
