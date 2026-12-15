using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.WhiteMage;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.HoldBurstWindow("p1", 101891, 152528);
        plan.AllowBurstWindow("p1", 152528, 167528);

        plan.OnMechanic("p1_25531_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 骑神开场平砍（死刑保护交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p1_25541_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 阿斯卡隆之威（顺劈死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p1_25565_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 雷枪穿天（致命多段AOE交节制覆盖魔炎）")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p1_25299_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 雷枪圣光剑舞（高伤死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p1_25542_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 古代爆震（全屏致命AOE交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p1_25543_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 天踵（致命换T死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p1_25553_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 圣杖龙眼之邪（运动会死刑保护交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p1_25577_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 圣杖神圣彗星（击退前开沉稳咏唱）")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p1_25534_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 万物终结（致命转场AOE交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p1_26377_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 灭绝之诗（转P2致命AOE交节制）")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p1_26416_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 尾声平砍（死刑保护交水流幕）")
            .UseCommand("mit.ally.aquaveil");
    }
}
