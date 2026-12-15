using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Samurai;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5_000, 20_000);
        plan.AllowBurstWindow("p1", 65_000, 73_000);
        plan.AllowBurstWindow("p1", 125_000, 140_000);
        plan.AllowBurstWindow("p1", 185_000, 193_000);

        plan.OnMechanic("p1_49746_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 开场平A（高伤物理死刑交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_49746_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 物理平A2（高伤物理死刑交牵制）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_50722_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 制裁之光1（致命全团AOE交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_50179_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 恶狠狠毁荡2（致命死刑交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_49746_11", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 物理平A11（高伤物理死刑交牵制）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_50722_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 制裁之光2（致命全团AOE交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_49746_16", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 物理平A16（死刑交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
    }
}
