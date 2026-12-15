using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.WhiteMage;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 75395, 82270);

        plan.OnMechanic("p2_49982_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("虚无大冲击转场死刑：神祝祷单保")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p2_50016_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("暗影阶段首轮死刑：神赐之息预铺护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p2_50016_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("暗影阶段尾段死刑：神赐之息单保")
            .UseCommand("mit.ally.benison");
    }
}
