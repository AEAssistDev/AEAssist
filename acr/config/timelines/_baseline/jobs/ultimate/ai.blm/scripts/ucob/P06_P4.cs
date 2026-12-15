using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.BlackMage;

public sealed class P06_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 82612, 93849);
        plan.AllowBurstWindow("p4", 202612, 222612);

        plan.OnMechanic("p4_9950_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 群体八重奏百万核爆（击退前开沉稳咏唱防击退，兼顾旋风冲）")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p4_9914_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 双体阶段百万核爆（群体致命魔法AOE交昏乱）")
            .UseCommand("mit.party.addle");
        plan.OnMechanic("p4_9897_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 双塔尼亚死刑（致命死刑开魔罩自保）")
            .UseCommand("mit.self.manaward");
    }
}
