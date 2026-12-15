using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Reaper;

public sealed class P03_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 0, 9_355);
        plan.AllowBurstWindow("p2", 49_355, 57_355);
        plan.AllowBurstWindow("p2", 109_355, 129_355);

        plan.OnMechanic("p2", "p2_9917_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 热离子光束（全屏分摊高伤交神秘纹）")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_9909_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 巴哈姆特之爪 #2（物理死刑交牵制）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2", "p2_9910_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 凶鸟尖喙（高伤死刑交神秘纹）")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);
    }
}
