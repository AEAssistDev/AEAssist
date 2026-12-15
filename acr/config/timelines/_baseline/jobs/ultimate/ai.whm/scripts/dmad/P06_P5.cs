using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.WhiteMage;

public sealed class P06_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5", "p5-end");

        plan.HoldBurstWindow("p5", 7974, 17605);
        plan.AllowBurstWindow("p5", 17605, 32605);
        plan.AllowBurstWindow("p5-end", 10607, 17636);

        plan.OnMechanic("p5_49746_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 双体开场平砍（坦克保护交神祝祷）")
            .UseCommand("mit.ally.benison")
            .Confirm("divine-benison", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_47905_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 双体连发全屏AOE（致命伤害交全大赦）")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p5_49746_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 终极前平砍1（死刑保护交水流幕）")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p5_49746_6", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 终极前平砍2（死刑保护交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p5_49738_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 扑腾腾究极1（致命AOE交节制）")
            .UseCommand("mit.party.temperance")
            .Confirm("temperance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_49746_10", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 尾声平砍（死刑保护交神祝祷）")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p5_49738_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 扑腾腾究极2（转P6致命AOE交全大赦）")
            .UseCommand("mit.party.plenary");
    }
}
