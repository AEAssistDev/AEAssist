using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.WhiteMage;

public sealed class P05_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 92347, 100976);
        plan.AllowBurstWindow("p3", 212347, 227347);

        plan.OnMechanic("p3_9941_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 夷为平地（起手击飞死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_9941_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 夷为平地（击飞死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_9919_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 进军黑炎（黑炎分散前交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p3_9942_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 进军十亿核爆（致命AOE交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p3_9940_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 核爆吐息（三连吐息前交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_9943_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 黑炎风暴之翼（双T死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_9942_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 黑炎十亿核爆（致命AOE交节制）")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p3_9941_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 夷为平地（致命击飞死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p3_9912_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 灾厄天崩地裂（致命AOE交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p3_9940_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 核爆吐息（高伤死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_9942_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 连击十亿核爆（致命AOE交节制）")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p3_9941_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 夷为平地（致命击飞死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p3_9940_6", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 核爆吐息（死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
    }
}
