using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Gunbreaker;

public sealed class P08_P7Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p7");

        plan.HoldBurstWindow("p7", 32_840, 73_112);
        plan.AllowBurstWindow("p7", 73_112, 86_330);

        plan.OnMechanic("p7", "p7_11081_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 中高压（三运上天期间交铁壁）")
            .UseCommand("mit.self.rampart");

        plan.OnMechanic("p7", "p7_11075_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P7 羽枪（三运死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum");

        plan.OnMechanic("p7", "p7_11147_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 三运究极（落地致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal");

        plan.OnMechanic("p7", "p7_11144_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P7 以太波动（击退前开亲疏自行）")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p7", "p7_11145_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P7 以太炸弹（连续分摊魔法伤害交光之心）")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
    }
}
