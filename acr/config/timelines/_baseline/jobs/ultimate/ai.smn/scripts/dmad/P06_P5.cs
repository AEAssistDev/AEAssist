using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Summoner;

public sealed class P06_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5", "p5-end");

        plan.HoldBurstWindow("p5", 7974, 17605);
        plan.AllowBurstWindow("p5", 17605, 35605);
        plan.AllowBurstWindow("p5", 72470, 80470);
        plan.AllowBurstWindow("p5-end", 10607, 17636);

        plan.OnMechanic("p5_47892_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 开场致命全屏连击（连续AOE交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p5_49738_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 扑腾腾究极（第一轮致命全屏AOE交守护之光）")
            .UseCommand("mit.self.radiant_aegis");

        plan.OnMechanic("p5_49738_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 扑腾腾究极（第二轮致命全屏AOE交昏乱）")
            .UseCommand("mit.party.addle");
    }
}
