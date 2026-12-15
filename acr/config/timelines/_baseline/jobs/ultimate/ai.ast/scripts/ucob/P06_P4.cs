using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Astrologian;

public sealed class P06_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 61942, 81942);
        plan.AllowBurstWindow("p4", 181942, 201942);

        plan.OnMechanic("p4_9906_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 群龙八重奏·旋风冲（防击退交沉稳咏唱，覆盖后续百万核爆击退）")
            .UseCommand("util.anti_kb");

        plan.OnMechanic("p4_9951_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 群龙八重奏·百万核爆（上天连续分摊伤害交命运之轮）")
            .UseCommand("mit.party.collective_unconscious");

        plan.OnMechanic("p4_9896_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 双体·垂直下落（双T开场死刑交天星交错，爆发窗口内不设确认超时）")
            .UseCommand("mit.ally.celestial_intersection");

        plan.OnMechanic("p4_9917_1", TimelineAnchor.Impact, leadMs: 5000, windowMs: 2000)
            .Note("P4 双体·热离子光束（全屏分摊AOE交中间学派）")
            .UseCommand("mit.party.neutral_sect")
            .Confirm("neutral-sect", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_9914_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 双体·百万核爆（致命AOE交命运之轮）")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_9910_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 双体·凶鸟尖喙（死刑交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_9897_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 双体·死刑（双塔尼亚致命死刑交擢升）")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_9918_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 双体·凶鸟冲（第二轮死刑交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_9961_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 双体·万亿核爆（进黄金巴哈前致命AOE交命运之轮）")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
    }
}
