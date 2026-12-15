using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.Astrologian;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 74107, 94107);
        plan.AllowBurstWindow("p4", 194107, 214107);

        plan.OnMechanic("p4_45963_1", TimelineAnchor.Impact, leadMs: 0, windowMs: 2000)
            .Note("P4入场死刑「掉落」(Physical/Medium)：落地即时对当前T施放擢升")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_45963_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4第二轮死刑「掉落」(Physical/Medium)：天星交错护盾承伤")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47048_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4中前段平砍「攻击」(Magical/Low)：天星交错维持坦血")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_45926_1", TimelineAnchor.Impact, leadMs: 4500, windowMs: 2000)
            .Note("P4爆发前全屏AOE「施虐的尖啸」(Magical/High)：命运之轮提供群减与缓回")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_45936_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("致死级全屏AOE「致命的闭幕曲」(Magical/Lethal)：中间学派强效群盾护航")
            .UseCommand("mit.party.neutral_sect")
            .Confirm("neutral-sect", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47048_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("AOE后平砍「攻击」(Magical/Low)：天星交错护盾稳血")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47235_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("致死级死刑「音速流散」(Magical/Lethal)：擢升覆盖高额魔法死刑")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_45983_1", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("连续全屏AOE「音速集聚」(Magical/High)：命运之轮减伤覆盖分摊段")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47235_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第二轮致死死刑「音速流散」(Magical/Lethal)：天星交错护盾接住死刑")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47048_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("终盘前平砍「攻击」(Magical/Low)：天星交错缓冲单T压力")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_45987_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("终盘高压死刑「爆炸」(Magical/High)：擢升覆盖末段爆发期死刑")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_45955_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("终盘全屏AOE「粗暴之雨」(Magical/Medium)：命运之轮收尾群减")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
    }
}
