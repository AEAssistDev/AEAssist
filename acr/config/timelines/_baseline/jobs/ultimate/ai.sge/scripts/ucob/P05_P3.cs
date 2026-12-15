using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Sage;

public sealed class P05_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 92347, 100976);
        plan.AllowBurstWindow("p3", 212347, 232347);

        plan.OnMechanic("p3_9941_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 夷为平地（转阶段落地致命死刑交输血）")
            .UseCommand("mit.ally.haima");
        plan.OnMechanic("p3_9950_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 百万核爆（进军前高伤AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p3_9941_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 夷为平地（致命死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p3_9942_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 十亿核爆（进军后致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p3_9920_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 陨石流（黑炎连击高伤交整体论）")
            .UseCommand("mit.party.holos");
        plan.OnMechanic("p3_9942_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 十亿核爆（黑炎后致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p3_9940_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 核爆吐息（死刑前高伤吐息交输血）")
            .UseCommand("mit.ally.haima");
        plan.OnMechanic("p3_9941_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 夷为平地（致命死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p3_9912_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 天崩地裂（天地致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p3_9900_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 火球（天地分摊前高伤交智慧之爱）")
            .UseCommand("mit.party.philosophia");
        plan.OnMechanic("p3_9942_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 十亿核爆（天地后致命AOE交泛输血）")
            .UseCommand("mit.party.panhaima");
        plan.OnMechanic("p3_9940_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 核爆吐息（连击高伤吐息交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p3_9942_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 十亿核爆（连击后致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p3_9941_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 夷为平地（群龙前致命死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p3_9940_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 核爆吐息（吐息交输血）")
            .UseCommand("mit.ally.haima");
    }
}
