using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.BlackMage;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 97091, 117091);

        plan.OnMechanic("p3_45935_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命的闭幕曲：致命魔法全屏 AOE，提前挂昏乱降低团血爆发压力")
            .UseCommand("mit.party.addle");
        plan.OnMechanic("p3_45951_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("硬核之声：致命魔法高伤判定，提前开魔罩自保并保住天语")
            .UseCommand("mit.self.manaward");
        plan.OnMechanic("p3_45938_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("贪欲无厌：高伤魔法 AOE，转好即补昏乱覆 15s 团减")
            .UseCommand("mit.party.addle");
    }
}
