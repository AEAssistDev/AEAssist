using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M12S.Summoner;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 34849, 52849);
        plan.AllowBurstWindow("p2", 94849, 102849);
        plan.AllowBurstWindow("p2", 154849, 172849);

        plan.OnMechanic("p2_46251_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("分裂灾变 (死刑·魔法/致命) - 守护之光")
            .UseCommand("mit.self.radiant_aegis");
        plan.OnMechanic("p2_46295_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("补天之手 (全场AOE·魔法/致命) - 昏乱")
            .UseCommand("mit.party.addle")
            .Confirm("addle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46232_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("致命灾变 (死刑·魔法/致命) - 守护之光")
            .UseCommand("mit.self.radiant_aegis");
        plan.OnMechanic("p2_44489_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("喋血 (全场AOE·魔法/致命) - 昏乱")
            .UseCommand("mit.party.addle")
            .Confirm("addle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47559_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("追猎重击 (击退·物理/中伤) - 沉稳咏唱")
            .UseCommand("util.anti_kb")
            .Confirm("surecast", timeoutMs: 4000, phaseBound: true);
    }
}
