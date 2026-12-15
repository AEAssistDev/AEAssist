using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Paladin;

public sealed class P08_P7Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p7");

        plan.HoldBurstWindow("p7", 32840, 73112);
        plan.AllowBurstWindow("p7", 73112, 86330);

        plan.OnMechanic("p7_11081_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 中高压（三运上天连击死刑开铁壁）")
            .UseCommand("mit.self.rampart");
        plan.OnMechanic("p7_11075_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 羽枪（三运上天死刑交圣盾阵）")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p7_11147_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 究极（三运落地致命全屏AOE开神圣幕帘）")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p7_11144_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 以太波动（全团击退前开亲疏自行）")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p7_11145_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 以太炸弹（三运连爆致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
    }
}
