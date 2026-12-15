using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Sage;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 25000);

        plan.OnMechanic("p1_45716_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("开场高频死刑（TankBuster/Low）：预铺白牛清汁提供单减与回血")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p1_45716_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("连续死刑平A（TankBuster/Low）：给主坦套输血吸收多段伤害")
            .UseCommand("mit.ally.haima");
        plan.OnMechanic("p1_45670_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("超增压急行（Knockback/Medium）：提前开启沉稳咏唱免疫击退")
            .UseCommand("util.anti_kb")
            .Confirm("surecast", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45716_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("列车中段死刑（TankBuster/Low）：给坦克挂混合提升受疗")
            .UseCommand("mit.ally.krasis");
        plan.OnMechanic("p1_45680_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("无控急行（Raidwide/Lethal）：预开坚角清汁覆盖全屏致死物理AOE")
            .UseCommand("mit.party.kerachole");
    }
}
