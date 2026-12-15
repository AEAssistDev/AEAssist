using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Astrologian;

public sealed class P07_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 70106, 90106);
        plan.AllowBurstWindow("p5", 190106, 210106);

        plan.OnMechanic("p5_9964_1", TimelineAnchor.Impact, leadMs: 5000, windowMs: 2000)
            .Note("P5 黄金巴哈·无尽顿悟（第一轮全屏AOE交中间学派）")
            .UseCommand("mit.party.neutral_sect");

        plan.OnMechanic("p5_9962_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 第一轮死亡轮回（首击交擢升）")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5_9962_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第二轮死亡轮回（交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5_9964_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第二轮无尽顿悟（交命运之轮）")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5_9962_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 第三轮死亡轮回（交擢升）")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5_9963_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第三轮死亡轮回·二段（交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5_9964_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第四轮无尽顿悟（交命运之轮）")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5_9963_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第四轮死亡轮回·二段（交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
    }
}
