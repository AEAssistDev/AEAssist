using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.BlackMage;

public sealed class P07_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 90776, 110776);
        plan.AllowBurstWindow("p5", 210776, 230776);

        plan.OnMechanic("p5_9964_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 黄金巴哈开场无尽顿悟（群体致命魔法AOE交昏乱）")
            .UseCommand("mit.party.addle");
        plan.OnMechanic("p5_9962_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第一次死亡轮回（致命伤害开魔罩自保）")
            .UseCommand("mit.self.manaward");
        plan.OnMechanic("p5_9964_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第四次无尽顿悟（群体致命魔法AOE交昏乱）")
            .UseCommand("mit.party.addle");
        plan.OnMechanic("p5_9963_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第四次死亡轮回（终盘伤害开魔罩自保）")
            .UseCommand("mit.self.manaward");
    }
}
