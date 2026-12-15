using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Samurai;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5_000, 20_000);
        plan.AllowBurstWindow("p1", 65_000, 73_000);
        plan.HoldBurstWindow("p1", 101_891, 152_528);
        plan.AllowBurstWindow("p1", 152_528, 167_528);
        plan.AllowBurstWindow("p1", 185_000, 193_000);

        plan.OnMechanic("p1_25531_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 开场平A（高伤物理死刑交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_25542_1", TimelineAnchor.Impact, leadMs: 0, windowMs: 2000)
            .Note("P1 古代爆震（雷枪后致命全团AOE交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_25543_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 天踵（物理致命死刑交牵制）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_25571_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 神圣裂斩（圣杖上天多段物理分摊开天眼通自保）")
            .UseCommand("mit.self.tengentsu");

        plan.OnMechanic("p1_25577_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 神圣彗星（上天击退前开亲疏自行）")
            .UseCommand("util.anti_kb");

        plan.OnMechanic("p1_25534_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 万物终结（致命全团AOE交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_26377_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 灭绝之诗（转P2致命全团AOE交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
    }
}
