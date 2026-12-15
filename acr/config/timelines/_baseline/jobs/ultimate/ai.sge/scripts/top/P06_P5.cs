using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Sage;

public sealed class P06_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 19301, 38705);

        plan.OnMechanic("p5_33196_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 太阳射线（德尔塔前双坦死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p5_31489_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 太阳射线（德尔塔前双坦死刑交输血）")
            .UseCommand("mit.ally.haima")
            .Confirm("haima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_31624_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 代码：＊能＊（德尔塔）（一运致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p5_31587_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 补丁（德尔塔连线拉断交整体论）")
            .UseCommand("mit.party.holos");
        plan.OnMechanic("p5_31597_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 探测式波动炮（小电视连击交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p5_31529_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 能量投射（德尔塔大圈高伤AOE交智慧之爱）")
            .UseCommand("mit.party.philosophia");
        plan.OnMechanic("p5_33196_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 太阳射线（德尔塔后双坦死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
    }
}
