using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Fru.Dancer;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4", "p4-end");

        plan.AllowBurstWindow("p4", 11808, 31808);
        plan.AllowBurstWindow("p4", 64068, 72068);
        plan.HoldBurstWindow("p4", 104891, 153733);
        plan.AllowBurstWindow("p4", 153733, 160516);
        plan.AllowBurstWindow("p4-end", 0, 10605);

        plan.OnMechanic("p4_40250_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 无尽顿悟 #1（双体致命分摊交防守之桑巴）")
            .UseCommand("mit.party.shield_samba");
        plan.OnMechanic("p4_40298_1", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("P4 时间结晶（大圈转场致命AOE交治疗之华尔兹抬血）")
            .UseCommand("mit.party.curing_waltz");
        plan.OnMechanic("p4_40229_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 神圣之翼（结晶击退前开亲疏自行）")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p4_40250_2", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("P4 无尽顿悟 #2（二运收尾致命分摊交治疗之华尔兹抬血）")
            .UseCommand("mit.party.curing_waltz");
    }
}
