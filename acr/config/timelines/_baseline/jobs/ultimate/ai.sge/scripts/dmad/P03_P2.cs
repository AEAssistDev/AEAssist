using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Sage;

public sealed class P03_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 46417, 66417);
        plan.AllowBurstWindow("p2", 166417, 168746);

        plan.OnMechanic("p2_49746_1", TimelineAnchor.Impact, leadMs: 5500, windowMs: 2000)
            .Note("P2 攻击（高伤普攻交输血）")
            .UseCommand("mit.ally.haima")
            .Confirm("haima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_49740_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 终末双腕（开场致命死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p2_47804_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 遗弃末世（全屏致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p2_47808_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 咏唱危机·驱动（第1轮连击AOE交泛输血）")
            .UseCommand("mit.party.panhaima")
            .Confirm("panhaima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47809_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 咏唱危机·散碎（第2轮点名死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p2_47832_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 未来终结（高伤多段AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p2_47808_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 咏唱危机·驱动（第3轮连击AOE交整体论）")
            .UseCommand("mit.party.holos")
            .Confirm("holos", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47808_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 咏唱危机·驱动（第4轮连击AOE交智慧之爱）")
            .UseCommand("mit.party.philosophia")
            .Confirm("philosophia", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47806_7", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 光之波动（单点死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p2_47805_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 制裁之光（全屏致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p2_47823_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 破坏之翼（转场前致命死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p2_49740_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 终末双腕（转场前双段致命死刑交输血）")
            .UseCommand("mit.ally.haima")
            .Confirm("haima", timeoutMs: 4000, phaseBound: true);
    }
}
