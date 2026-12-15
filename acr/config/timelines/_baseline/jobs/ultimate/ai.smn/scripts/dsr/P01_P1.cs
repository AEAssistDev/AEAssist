using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Summoner;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 23000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.HoldBurstWindow("p1", 101891, 152528);
        plan.AllowBurstWindow("p1", 152528, 170528);
        plan.AllowBurstWindow("p1", 185000, 193000);

        plan.OnMechanic("p1_25531_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 攻击（起手高伤死刑交守护之光）")
            .UseCommand("mit.self.radiant_aegis");

        plan.OnMechanic("p1_25542_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 古代爆震（雷枪落地致命AOE交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p1_25543_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 天踵（高伤死刑交守护之光）")
            .UseCommand("mit.self.radiant_aegis");

        plan.OnMechanic("p1_25577_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 神圣彗星（圣杖击退前开沉稳咏唱防击退）")
            .UseCommand("util.anti_kb");

        plan.OnMechanic("p1_25534_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 万物终结（致命AOE交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p1_26377_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 灭绝之诗（软狂暴致命AOE交守护之光）")
            .UseCommand("mit.self.radiant_aegis");
    }
}
