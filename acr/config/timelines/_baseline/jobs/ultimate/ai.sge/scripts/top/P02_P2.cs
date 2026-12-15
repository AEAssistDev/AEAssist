using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Sage;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.HoldBurstWindow("p2", 0, 3384);
        plan.AllowBurstWindow("p2", 3384, 23384);
        plan.AllowBurstWindow("p2", 123384, 139313);

        plan.OnMechanic("p2_31742_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 攻击（一运后双Boss高伤普攻交输血）")
            .UseCommand("mit.ally.haima")
            .Confirm("haima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_31743_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 攻击（双Boss高伤普攻交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p2_31538_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 欧米茄陨石流星（二运分摊连击致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p2_31524_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 宇宙记忆（转P3致命AOE交泛输血）")
            .UseCommand("mit.party.panhaima")
            .Confirm("panhaima", timeoutMs: 4000, phaseBound: true);
    }
}
