using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Sage;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 25000);
        plan.AllowBurstWindow("p1", 125000, 145000);

        plan.OnMechanic("p1_50179_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 恶狠狠毁荡（起手第1段致命死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p1_50401_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 恶狠狠毁荡（第2段致命死刑交输血）")
            .UseCommand("mit.ally.haima")
            .Confirm("haima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_47786_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 爆炸（多段爆破致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p1_50722_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 制裁之光（第1次全屏致命AOE交泛输血）")
            .UseCommand("mit.party.panhaima")
            .Confirm("panhaima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49739_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 超驱动（第1次致命死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p1_50722_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 制裁之光（第2次全屏致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p1_49739_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 超驱动（第2次致命死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
    }
}
