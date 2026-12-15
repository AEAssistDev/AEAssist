using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M12S.Astrologian;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 34349, 54349);
        plan.AllowBurstWindow("p2", 154349, 174349);

        plan.OnMechanic("p2_46251_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("野性分裂后致死死刑「分裂灾变」(Magical/Lethal)：擢升覆盖单T高伤")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46295_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2致死全屏「补天之手」(Magical/Lethal)：命运之轮开启群体减伤")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46237_1", TimelineAnchor.Impact, leadMs: 5000, windowMs: 2000)
            .Note("爆发期致死全屏「极饿伸展」(Magical/Lethal)：中间学派铺设强效群盾")
            .UseCommand("mit.party.neutral_sect")
            .Confirm("neutral-sect", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46230_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2连段死刑首击「致命灾变」(Magical/High)：天星交错护盾承伤")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46232_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2连段死刑二击「致命灾变」(Magical/Lethal)：擢升减伤与延迟回血")
            .UseCommand("mit.ally.exaltation")
            .Confirm("exaltation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_44489_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致死全屏「喋血」(Magical/Lethal)：命运之轮覆盖减伤与HOT")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47559_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2末段击退「追猎重击」(Knockback/Medium)：开启沉稳咏唱防击退")
            .UseCommand("util.anti_kb")
            .Confirm("surecast", timeoutMs: 4000, phaseBound: true);
    }
}
