using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Machinist;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 40_381, 55_381);
        plan.AllowBurstWindow("p6", 160_381, 175_381);
        plan.HoldBurstWindow("p6", 241_126, 245_884);

        plan.OnMechanic("p6", "p6_33197_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 太阳射线 #1（西格玛后致命死刑交武装解除）")
            .UseCommand("mit.party.dismantle")
            .Confirm("dismantle", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6", "p6_32789_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 代码：＊能＊（欧米茄）（致命全屏AOE交策动）")
            .UseCommand("mit.party.tactician")
            .Confirm("tactician", timeoutMs: 4000, phaseBound: true);
    }
}
