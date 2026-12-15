using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Monk;

public sealed class P06_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 62442, 70442);
        plan.AllowBurstWindow("p4", 82612, 93849);
        plan.AllowBurstWindow("p4", 182442, 190442);
        plan.AllowBurstWindow("p4", 202612, 222612);

        plan.OnMechanic("p4_9906_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 旋风冲（八重奏不可选中期间击退前开亲疏自行）")
            .UseCommand("util.anti_kb");

        plan.OnMechanic("p4_9914_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 百万核爆（双体阶段致命AOE交真言增疗）")
            .UseCommand("mit.party.mantra")
            .Confirm("mantra", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_9897_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 死刑 #1（双体致命物理死刑交牵制）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_9910_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 凶鸟尖喙 #1（双体致命死刑开金刚极意自保）")
            .UseCommand("mit.self.riddle_of_earth");
    }
}
