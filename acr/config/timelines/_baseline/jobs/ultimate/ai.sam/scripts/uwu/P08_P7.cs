using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Samurai;

public sealed class P08_P7Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p7");

        plan.HoldBurstWindow("p7", 32_840, 73_112);
        plan.AllowBurstWindow("p7", 73_112, 86_330);

        plan.OnMechanic("p7_11083_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P7 寒风之歌（三运上天高伤AOE开天眼通自保）")
            .UseCommand("mit.self.tengentsu");

        plan.OnMechanic("p7_11147_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P7 三运究极（落地致命全团AOE交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p7_11144_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P7 以太波动（击退前开亲疏自行）")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);
    }
}
