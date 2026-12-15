using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Sage;

public sealed class P05_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.OnMechanic("p4_31615_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 波动炮（连续分摊波动炮交泛输血）")
            .UseCommand("mit.party.panhaima")
            .Confirm("panhaima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_31612_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 蓝屏（P4末尾致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
    }
}
