using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Scholar;

public sealed class P05_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 82362, 92170);

        plan.OnMechanic("p5", "p5_27530_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 风枪螺旋枪（分摊死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p5", "p5_25542_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 古代爆震 #1（落地致命AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p5", "p5_25542_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 古代爆震 #1（召唤炽天铺慰藉盾）")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p5", "p5_25542_1", TimelineAnchor.Impact, leadMs: 1000, windowMs: 2000)
            .Note("P5 古代爆震 #1（叠加异想的幻光减魔伤+增疗）")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p5", "p5_25543_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 天踵 #1（换T致命死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p5", "p5_25542_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 古代爆震 #2（死刻落地致命AOE交野战治疗阵）")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p5", "p5_25542_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 古代爆震 #2（叠加疾风怒涛之计）")
            .UseCommand("mit.party.expedient");
        plan.OnMechanic("p5", "p5_25531_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 尾段平A（死刑交深谋远虑之策）")
            .UseCommand("mit.ally.excogitation");
        plan.OnMechanic("p5", "p5_25543_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 天踵 #2（死刑交生命回生法）")
            .UseCommand("mit.ally.protraction");
    }
}
