using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.WhiteMage;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 92805, 107805);

        plan.OnMechanic("p2_18882_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 龙卷风1（双体开场AOE交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p2_18487_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 光子炮1（致命多段分摊前交节制）")
            .UseCommand("mit.party.temperance")
            .Confirm("temperance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_18497_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 冲击雷1（引导死刑交神祝祷）")
            .UseCommand("mit.ally.benison")
            .Confirm("divine-benison", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_18497_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 冲击雷2（引导死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p2_18496_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 冲击波2（冰阶段AOE交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p2_18497_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 冲击雷3（引导死刑交神祝祷）")
            .UseCommand("mit.ally.benison")
            .Confirm("divine-benison", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_18487_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 光子炮2（高伤死刑交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p2_18503_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 双重火箭飞拳（致命死刑交水流幕）")
            .UseCommand("mit.ally.aquaveil");
    }
}
