using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.WhiteMage;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 10607, 17636);
        plan.AllowBurstWindow("p6", 130607, 145607);
        plan.AllowBurstWindow("p6", 250607, 265607);

        plan.OnMechanic("p6_50771_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 魔击1（致命死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p6_47954_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 终结死刑1（致命伤害交神祝祷）")
            .UseCommand("mit.ally.benison")
            .Confirm("divine-benison", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_47941_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 连续高伤点名死刑（坦克保护交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p6_47937_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 连续多段AOE2（高伤分摊交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p6_50771_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 魔击3（致命死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p6_47955_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 终结死刑2（致命伤害交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p6_47925_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 末段究极连发1（致命全屏AOE交节制）")
            .UseCommand("mit.party.temperance")
            .Confirm("temperance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_47926_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 末段究极连发2（致命全屏AOE交全大赦）")
            .UseCommand("mit.party.plenary");
    }
}
