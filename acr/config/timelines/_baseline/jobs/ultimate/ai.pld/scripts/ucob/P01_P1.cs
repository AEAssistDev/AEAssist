using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Paladin;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.AllowBurstWindow("p1", 125000, 135645);

        plan.OnMechanic("p1_9900_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球（全团高伤AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9897_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 死刑（开场高伤物理死刑开壁垒）")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9897_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 死刑（高伤物理死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron")
            .Confirm("sheltron", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9900_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球（全团高伤AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9897_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 死刑（致命物理死刑开警戒）")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9897_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 死刑（致命物理死刑叠圣盾阵）")
            .UseCommand("mit.self.sheltron")
            .Confirm("sheltron", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9896_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 垂直下落（高伤物理死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9900_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球（高伤AOE开神圣幕帘）")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9897_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 死刑（高伤物理死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron")
            .Confirm("sheltron", timeoutMs: 4000, phaseBound: true);
    }
}
