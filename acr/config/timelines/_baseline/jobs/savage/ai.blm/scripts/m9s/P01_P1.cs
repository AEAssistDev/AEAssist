using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.BlackMage;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 25000);

        plan.OnMechanic("p1_45956_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("魅亡之音：开场高伤魔法 AOE，提前挂昏乱减轻团队治疗压力")
            .UseCommand("mit.party.addle");
        plan.OnMechanic("p1_45951_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("硬核之声：致命魔法高伤判定，开启魔罩吸收 30% 最大生命伤害")
            .UseCommand("mit.self.manaward");
    }
}
