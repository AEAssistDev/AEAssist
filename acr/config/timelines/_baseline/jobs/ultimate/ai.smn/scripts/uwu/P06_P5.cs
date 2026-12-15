using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Summoner;

public sealed class P06_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 29052, 37052);
        plan.AllowBurstWindow("p5", 82235, 99023);

        plan.OnMechanic("p5_11131_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 一运追踪射线（高伤死刑前开守护之光兼顾引爆炸弹）")
            .UseCommand("mit.self.radiant_aegis");

        plan.OnMechanic("p5_11092_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 寒风之啸（一运结束致命AOE交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p5_11131_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 追踪射线（一运末高伤死刑交守护之光）")
            .UseCommand("mit.self.radiant_aegis");
    }
}
