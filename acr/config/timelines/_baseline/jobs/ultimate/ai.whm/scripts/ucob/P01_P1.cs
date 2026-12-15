using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.WhiteMage;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 125000, 135645);

        plan.OnMechanic("p1_9896_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 垂直下落（坦克死刑交神祝祷）")
            .UseCommand("mit.ally.benison")
            .Confirm("divine-benison", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9900_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球分摊（致命AOE交节制）")
            .UseCommand("mit.party.temperance")
            .Confirm("temperance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9897_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 死刑（顺劈换T死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p1_9897_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 死刑（顺劈换T死刑交神祝祷）")
            .UseCommand("mit.ally.benison")
            .Confirm("divine-benison", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9900_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 火球分摊（致命AOE交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p1_9897_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 死刑（致命顺劈换T死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p1_9896_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 垂直下落（高伤死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p1_9900_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 慢击杀火球（高伤AOE交节制）")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p1_9897_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 慢击杀死刑（高伤死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
    }
}
