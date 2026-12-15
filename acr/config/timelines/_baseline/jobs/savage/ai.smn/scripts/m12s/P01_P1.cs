using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M12S.Summoner;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 23000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.AllowBurstWindow("p1", 125000, 143000);
        plan.AllowBurstWindow("p1", 185000, 193000);

        plan.OnMechanic("p1_46295_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("补天之手 (全场AOE·魔法/致命) - 昏乱")
            .UseCommand("mit.party.addle")
            .Confirm("addle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46254_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("细胞轰炸 (全场AOE·魔法/致命) - 守护之光")
            .UseCommand("mit.self.radiant_aegis");
        plan.OnMechanic("p1_46295_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("补天之手 (全场AOE·魔法/致命) - 昏乱")
            .UseCommand("mit.party.addle")
            .Confirm("addle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46260_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("细胞爆炸 (死刑·魔法/高伤) - 守护之光")
            .UseCommand("mit.self.radiant_aegis");
    }
}
