using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Astrologian;

public sealed class P05_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 82362, 92170);

        plan.OnMechanic("p5_29346_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 风枪·穿天（上天阶段连线死刑交天星交错）")
            .UseCommand("mit.ally.celestial_intersection");

        plan.OnMechanic("p5_27530_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 风枪·螺旋枪（致命顺劈死刑交擢升）")
            .UseCommand("mit.ally.exaltation");

        plan.OnMechanic("p5_25542_1", TimelineAnchor.Impact, leadMs: 4000, windowMs: 2000)
            .Note("P5 古代爆震（风枪落地全屏致命AOE交大宇宙）")
            .UseCommand("mit.party.macrocosmos");

        plan.OnMechanic("p5_25543_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 天踵（第一轮换T致命死刑交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5_25541_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 阿斯卡隆之威（天踵后致命顺劈死刑交天星交错第二层）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5_25553_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 死刻·龙眼之邪（陨石阶段死刑交天星交错）")
            .UseCommand("mit.ally.celestial_intersection");

        plan.OnMechanic("p5_25542_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 古代爆震（死刻落地全屏致命AOE交命运之轮）")
            .UseCommand("mit.party.collective_unconscious");

        plan.OnMechanic("p5_25531_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 天踵前平A死刑（交擢升）")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5_25543_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 天踵（第二轮换T死刑交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
    }
}
