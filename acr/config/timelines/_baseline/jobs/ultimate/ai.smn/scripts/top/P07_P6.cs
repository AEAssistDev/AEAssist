using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Summoner;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 40381, 58381);
        plan.AllowBurstWindow("p6", 160381, 178147);
        plan.AllowBurstWindow("p6", 218287, 226287);
        plan.HoldBurstWindow("p6", 241126, 245884);

        plan.OnMechanic("p6_33197_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 西格玛后太阳射线（高伤死刑交守护之光）")
            .UseCommand("mit.self.radiant_aegis");

        plan.OnMechanic("p6_32789_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 代码：＊能＊（欧米茄开场致命AOE交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p6_32626_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 盲信（欧米茄狂暴前高伤AOE交守护之光）")
            .UseCommand("mit.self.radiant_aegis");
    }
}
