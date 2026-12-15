using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Reaper;

public sealed class P05_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 32_347, 40_347);
        plan.HoldBurstWindow("p3", 92_347, 112_517);
        plan.AllowBurstWindow("p3", 112_517, 132_517);
        plan.AllowBurstWindow("p3", 212_347, 220_347);
        plan.AllowBurstWindow("p3", 232_517, 245_585);

        plan.OnMechanic("p3", "p3_9950_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 百万核爆 #1（黑炎前高伤全屏交神秘纹）")
            .UseCommand("mit.self.arcane_crest");

        plan.OnMechanic("p3", "p3_9941_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 夷为平地 #2（致命物理死刑交牵制）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9942_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 十亿核爆 #1（黑炎落地致命AOE交神秘纹）")
            .UseCommand("mit.self.arcane_crest");

        plan.OnMechanic("p3", "p3_9942_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 十亿核爆 #2（厄运流转落地致命AOE交神秘纹）")
            .UseCommand("mit.self.arcane_crest");

        plan.OnMechanic("p3", "p3_9941_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 夷为平地 #3（致命物理死刑交牵制）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9942_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 十亿核爆 #4（群龙八重奏前致命AOE交神秘纹）")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_9941_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 夷为平地 #4（致命物理死刑交牵制）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
    }
}
