using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Gunbreaker;

/// <summary>
/// 恩欧歼殛战 P1（恩欧 前半）绝枪战士脚本。
/// </summary>
public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.AllowBurstWindow("p1", 125000, 140000);

        plan.OnMechanic("p1_49937_1", TimelineAnchor.Impact, leadMs: 760, windowMs: 2000)
            .Note("开场换坦死刑 (TankBuster/Magical/High) - 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49937_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("换坦高伤死刑 (TankBuster/Magical/High) - 大星云魔法通用减伤")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49984_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("回归重波动 (Raidwide/Magical/Lethal) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49937_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("平A死刑 (TankBuster/Magical/Low) - 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50042_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("核心熔毁 (MultiHit/Magical/High) - 光之心全团魔法减伤")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49937_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("平A死刑 (TankBuster/Magical/Low) - 极光")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50007_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("强爆炸第一段 (TankBuster/Magical/High) - 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50007_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("强爆炸第二段 (TankBuster/Magical/High) - 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49937_6", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("平A死刑 (TankBuster/Magical/Low) - 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50044_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("深度冻结 (Raidwide/Magical/Lethal) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50049_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("流星雨 (Raidwide/Magical/Lethal) - 光之心全团魔法减伤")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49937_8", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("转场前平A死刑 (TankBuster/Magical/Low) - 极光")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);
    }
}
