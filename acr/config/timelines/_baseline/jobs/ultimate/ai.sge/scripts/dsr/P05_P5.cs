using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Sage;

public sealed class P05_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 82362, 92170);

        plan.OnMechanic("p5_27530_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 螺旋枪（至天风枪致命死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p5_25542_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 古代爆震（风枪后致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p5_25543_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 天踵（换坦致命死刑交输血）")
            .UseCommand("mit.ally.haima")
            .Confirm("haima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_25542_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 古代爆震（死刻后致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p5_25531_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 攻击（死刻后高伤死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
    }
}
