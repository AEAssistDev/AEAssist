using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M11S.Astrologian;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 18812, 38812);
        plan.AllowBurstWindow("p3", 138812, 158812);
        plan.AllowBurstWindow("p3", 258812, 278812);
        plan.AllowBurstWindow("p3", 378812, 396312);

        plan.OnMechanic("p3_46122_1", TimelineAnchor.Impact, leadMs: 8000, windowMs: 2000)
            .Note("P2转场致死大伤害「举世无双的霸王」(Physical/Lethal)：中间学派长效群盾护航")
            .UseCommand("mit.party.neutral_sect")
            .Confirm("neutral-sect", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46124_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("致死级魔法死刑「火焰流」(Magical/Lethal)：对目标T施放擢升减伤")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46085_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("火焰流后平砍死刑「攻击」(Physical/High)：天星交错护盾承伤")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46138_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致死全屏连击「大火」(Magical/Lethal)：命运之轮开启群体减伤")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46134_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("致死双死刑首段「夺命链」(Magical/Lethal)：擢升覆盖高额魔法死刑")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46134_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致死双死刑二段「夺命链」(Magical/Lethal)：天星交错护盾接住后续")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_47760_1", TimelineAnchor.Impact, leadMs: 6000, windowMs: 2000)
            .Note("致死级全屏斩击「绝命分断击」(Physical/Lethal)：提前开中间学派刷足群盾")
            .UseCommand("mit.party.neutral_sect")
            .Confirm("neutral-sect", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46085_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("爆发期平砍「攻击」(Physical/Low)：天星交错维持坦血")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46085_9", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("陨石前平砍「攻击」(Physical/Low)：擢升延迟回血稳坦")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46085_10", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("陨石震期间平砍「攻击」(Physical/Low)：天星交错护盾")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46085_12", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("二轮陨石前平砍「攻击」(Physical/Low)：补天星交错护盾")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46153_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致死多段分摊「重陨石」(Magical/Lethal)：命运之轮覆盖群减与HOT")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46085_14", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("重陨石后平砍「攻击」(Physical/Low)：天星交错稳血")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46086_1", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("致死级全屏「天顶的主宰」(Physical/Lethal)：中间学派强效群盾护航")
            .UseCommand("mit.party.neutral_sect")
            .Confirm("neutral-sect", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46124_2", TimelineAnchor.Impact, leadMs: 4000, windowMs: 2000)
            .Note("二轮致死死刑「火焰流」(Magical/Lethal)：擢升提前挂好覆盖减伤")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46085_17", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3后段平砍「攻击」(Physical/Low)：天星交错护盾过渡")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46086_2", TimelineAnchor.Impact, leadMs: 6000, windowMs: 2000)
            .Note("二轮致死全屏「天顶的主宰」(Physical/Lethal)：命运之轮覆群减并尽早转CD")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46164_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("终盘连续死刑「融解轰击」(Magical/Medium)：天星交错护盾承伤")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46166_1", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("终盘致死死刑「轰击」(Magical/Lethal)：擢升覆盖高额魔法死刑")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46086_3", TimelineAnchor.Impact, leadMs: 1000, windowMs: 2000)
            .Note("狂暴前致死全屏「天顶的主宰」(Physical/Lethal)：命运之轮群减稳住血线")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46174_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("狂暴前末段死刑「碎心踢」(Magical/High)：天星交错护盾收尾")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
    }
}
