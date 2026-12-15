using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Dancer;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2", "fire-end");

        plan.HoldBurstWindow("p2", 0, 13525);
        plan.AllowBurstWindow("p2", 13525, 33525);
        plan.AllowBurstWindow("p2", 52656, 60656);

        plan.OnMechanic("p2_11102_1", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("P2 地狱之火炎 #1（落地全屏AOE交治疗之华尔兹抬血）")
            .UseCommand("mit.party.curing_waltz");
        plan.OnMechanic("p2_11095_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 火神爆裂（击退前开亲疏自行）")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p2_11102_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 地狱之火炎 #2（楔子后致命AOE交防守之桑巴）")
            .UseCommand("mit.party.shield_samba");
    }
}
