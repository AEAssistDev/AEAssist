using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Sage;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1", "p1-end");

        plan.AllowBurstWindow("p1", 5000, 25000);
        plan.HoldBurstWindow("p1-end", 0, 3384);
        plan.AllowBurstWindow("p1-end", 3384, 4586);

        plan.OnMechanic("p1_31498_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 冲击波（连线接炮第1次死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p1_31498_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 冲击波（连线接炮第2次死刑交输血）")
            .UseCommand("mit.ally.haima")
            .Confirm("haima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_31503_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 大功率波动炮P（全能之主分散分摊交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p1_31504_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 扩散波动炮P（慢轴末尾死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p1_31505_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 波动炮P（慢轴末尾连击交泛输血）")
            .UseCommand("mit.party.panhaima")
            .Confirm("panhaima", timeoutMs: 4000, phaseBound: true);
    }
}
