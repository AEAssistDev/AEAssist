using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Sage;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 31927, 51927);
        plan.AllowBurstWindow("p6", 151927, 171927);

        plan.OnMechanic("p6_27970_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 无尽轮回（第1次冰火吐息致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p6_27972_1", TimelineAnchor.Impact, leadMs: 6000, windowMs: 2000)
            .Note("P6 无尽轮回（第1次冰火吐息交泛输血）")
            .UseCommand("mit.party.panhaima")
            .Confirm("panhaima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_27974_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 死亡轮回（大圈踩塔连续AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p6_27965_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 交错吐息（双龙死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p6_27970_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 无尽轮回（第2次冰火吐息致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p6_27972_2", TimelineAnchor.Impact, leadMs: 6000, windowMs: 2000)
            .Note("P6 无尽轮回（第2次冰火吐息交整体论）")
            .UseCommand("mit.party.holos")
            .Confirm("holos", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_27945_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 神圣之羽（圣龙死刑交输血）")
            .UseCommand("mit.ally.haima")
            .Confirm("haima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_27953_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 灭杀的誓言（传毒死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p6_27967_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 圣力俯冲（双龙俯冲致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p6_26810_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 苦闷怒嚎（邪眼上天AOE交智慧之爱覆盖冲击波）")
            .UseCommand("mit.party.philosophia");
        plan.OnMechanic("p6_29752_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 异史终结（进P7转场致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
    }
}
