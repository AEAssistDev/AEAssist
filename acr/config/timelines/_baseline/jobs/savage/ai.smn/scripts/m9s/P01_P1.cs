using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.Summoner;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 23000);

        plan.OnMechanic("p1_45956_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("魅亡之音 (全场AOE·魔法/高伤) - 昏乱")
            .UseCommand("mit.party.addle")
            .Confirm("addle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45926_1", TimelineAnchor.Impact, leadMs: 4000, windowMs: 2000)
            .Note("施虐的尖啸 (全场AOE·魔法/高伤) - 守护之光")
            .UseCommand("mit.self.radiant_aegis");
    }
}
