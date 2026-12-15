using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.Pictomancer;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 37091, 45091);
        plan.AllowBurstWindow("p3", 97091, 117091);

        plan.OnMechanic("p3_45935_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命的闭幕曲：致命魔法全屏，开启昏乱")
            .UseCommand("mit.party.addle")
            .Confirm("addle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45938_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("贪欲无厌：高伤害魔法全屏，开启昏乱")
            .UseCommand("mit.party.addle")
            .Confirm("addle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45926_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("施虐的尖啸：高伤害魔法全屏，开启守护之涂鸦")
            .UseCommand("mit.party.tempera_grassa");
    }
}
