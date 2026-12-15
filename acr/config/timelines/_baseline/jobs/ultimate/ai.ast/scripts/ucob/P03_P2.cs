using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Astrologian;

public sealed class P03_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 0, 8855);
        plan.AllowBurstWindow("p2", 108855, 128855);

        plan.OnMechanic("p2_9909_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 巴哈姆特之爪（第一轮死刑连击交擢升）")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_9927_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 雷光链（点名连带伤害交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_9917_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 热离子光束（分摊全屏AOE交命运之轮）")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_9909_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 巴哈姆特之爪（第二轮死刑连击交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_9910_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 凶鸟尖喙（死刑点名交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
    }
}
