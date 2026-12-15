using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.WhiteMage;

public sealed class P06_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 62442, 77442);
        plan.AllowBurstWindow("p4", 182442, 197442);

        plan.OnMechanic("p4_9906_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 八重奏旋风冲（击退前开沉稳咏唱）")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p4_9896_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 双体落地垂直下落（坦克死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_9917_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 双体热离子光束（高伤AOE交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p4_9914_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 双体百万核爆（致命AOE交节制）")
            .UseCommand("mit.party.temperance")
            .Confirm("temperance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_9897_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 双体死刑（致命换T死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p4_9910_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 双体凶鸟尖喙（致命死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_9918_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 双体凶鸟冲（死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_9961_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 万亿核爆（转场致命AOE交全大赦）")
            .UseCommand("mit.party.plenary");
    }
}
