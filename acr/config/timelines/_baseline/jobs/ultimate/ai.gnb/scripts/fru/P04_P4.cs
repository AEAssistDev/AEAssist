using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Fru.Gunbreaker;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4", "p4-end");

        plan.AllowBurstWindow("p4", 11808, 26808);
        plan.AllowBurstWindow("p4", 64068, 72068);
        plan.HoldBurstWindow("p4", 104891, 153733);
        plan.AllowBurstWindow("p4", 153733, 160516);
        plan.AllowBurstWindow("p4-end", 0, 8217);

        plan.OnMechanic("p4_40177_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 双Boss接怪阶段魔法重击（刚玉之心减伤）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_40284_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P4 真夜舞蹈第一段物理死刑（铁壁减伤）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_40284_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 真夜舞蹈第一段（刚玉之心补强）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_40285_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P4 真夜舞蹈第二段物理死刑（星云高额减伤）")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_40285_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 真夜舞蹈第二段（极光自回续航）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_40250_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 无尽顿悟AOE（雪仇群体减伤）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_40298_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 时间结晶AOE（光之心全队魔法减伤）")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_40241_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 圣龙气息第二段魔法死刑（不可选中期刚玉之心减伤）")
            .UseCommand("mit.self.heart_of_corundum");
        plan.OnMechanic("p4_40229_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 神圣之翼击退机制（不可选中期亲疏自行防击退）")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p4_40289_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 碎灵一击物理伤害（不可选中期极光持续恢复）")
            .UseCommand("mit.self.aurora");
        plan.OnMechanic("p4_40250_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 收尾无尽顿悟AOE（雪仇覆盖全队伤害）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
    }
}
