using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Reaper;

public sealed class P05_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 82_362, 92_170);

        plan.OnMechanic("p5", "p5_25542_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 古代爆震 #1（风枪后致命全屏AOE交神秘纹）")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_25543_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 天踵 #1（致命物理死刑交牵制）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_25542_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 古代爆震 #2（死刻后致命全屏AOE交神秘纹）")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);
    }
}
