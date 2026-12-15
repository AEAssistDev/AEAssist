using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.Dancer;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 30386, 50386);
        plan.AllowBurstWindow("p2", 90386, 94889);

        plan.OnMechanic("p2_46540_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("惊涛骇浪 · 击退机制 → 亲疏自行防击退")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p2_46521_1", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("斗志昂扬 · 魔法全屏中伤 → 治疗之华尔兹")
            .UseCommand("mit.party.curing_waltz")
            .Confirm("curing-waltz", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47050_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限炫技 · 魔法全屏致命 → 守卫之桑巴")
            .UseCommand("mit.party.shield_samba");
    }
}
