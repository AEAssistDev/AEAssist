using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Gunbreaker;

/// <summary>
/// 格莱杨拉波尔歼殛战 P1（末日列车 前半）绝枪战士脚本。
/// </summary>
public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 65000, 67148);

        plan.OnMechanic("p1_45716_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("开场平A死刑 (TankBuster/Magical/Low) - 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45716_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("魔导平A死刑 (TankBuster/Magical/Low) - 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45670_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("超增压急行 (Knockback/Physical/Medium) - 亲疏自行防击退")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45716_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("魔导平A死刑 (TankBuster/Magical/Low) - 极光")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45716_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("魔导平A死刑 (TankBuster/Magical/Low) - 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45680_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("无控急行 (Raidwide/Physical/Lethal) - 雪仇全团物理减伤")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45716_5", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("转场前死刑 (TankBuster/Magical/Low) - 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
    }
}
