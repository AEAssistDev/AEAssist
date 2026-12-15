using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.RedMage;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 14607, 22607);
        plan.AllowBurstWindow("p4", 74607, 94607);
        plan.AllowBurstWindow("p4", 134607, 142607);
        plan.AllowBurstWindow("p4", 194607, 214607);

        plan.OnMechanic("p4_45956_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("魅亡之音 (魔法AOE/高伤) · 抗死")
            .UseCommand("mit.party.magick_barrier")
            .Confirm("magick-barrier", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_45936_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命的闭幕曲 (魔法AOE/致命) · 昏乱")
            .UseCommand("mit.party.addle")
            .Confirm("addle", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_45985_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("血锁牢狱 (魔法AOE/高伤) · 抗死")
            .UseCommand("mit.party.magick_barrier")
            .Confirm("magick-barrier", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_45955_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("粗暴之雨 (魔法AOE/中伤) · 昏乱")
            .UseCommand("mit.party.addle");
    }
}
