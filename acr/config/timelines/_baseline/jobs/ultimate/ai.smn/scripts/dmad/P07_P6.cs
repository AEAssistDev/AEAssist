using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Summoner;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 10607, 17636);
        plan.AllowBurstWindow("p6", 65472, 73472);
        plan.AllowBurstWindow("p6", 130607, 148607);
        plan.AllowBurstWindow("p6", 185472, 193472);
        plan.AllowBurstWindow("p6", 250607, 268472);

        plan.OnMechanic("p6_50771_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 魔击（开场致命死刑连段交守护之光）")
            .UseCommand("mit.self.radiant_aegis");

        plan.OnMechanic("p6_50771_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 魔击（中段致命死刑连段交守护之光）")
            .UseCommand("mit.self.radiant_aegis");

        plan.OnMechanic("p6_47925_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 究极连发前置（连续致命全屏AOE前交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p6_47929_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 究极连发（连续致命全屏AOE开守护之光）")
            .UseCommand("mit.self.radiant_aegis");
    }
}
