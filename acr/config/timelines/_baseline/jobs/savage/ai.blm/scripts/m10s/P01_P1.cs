using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.BlackMage;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 25000);

        plan.OnMechanic("p1_46518_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("炽焰冲击：高危单体/点名判定，开启魔罩吸收 30% 最大生命伤害")
            .UseCommand("mit.self.manaward");
        plan.OnMechanic("p1_46538_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("火浪回切：高伤魔法全屏 AOE，提前挂昏乱减轻团队减伤压力")
            .UseCommand("mit.party.addle");
    }
}
