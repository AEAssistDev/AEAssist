using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Gunbreaker;

/// <summary>
/// 恩欧歼殛战 P4（追尾波动 终盘）绝枪战士脚本。
/// </summary>
public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 50030, 65030);

        plan.OnMechanic("p4_49985_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("聚能波动 (TankBuster/Magical/Medium) - 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_49937_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("平A死刑 (TankBuster/Magical/Medium) - 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_49937_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("平A死刑 (TankBuster/Magical/Low) - 极光")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_49937_5", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("终盘平A死刑 (TankBuster/Magical/Medium) - 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
    }
}
