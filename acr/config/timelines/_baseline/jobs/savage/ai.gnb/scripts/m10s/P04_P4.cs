using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.Gunbreaker;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 22397, 37397);
        plan.AllowBurstWindow("p4", 82397, 90397);
        plan.AllowBurstWindow("p4", 142397, 157397);

        plan.OnMechanic("p4_46545_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("极限浪波 (死刑魔法/低伤) · 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46546_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("极限浪波 (死刑魔法/低伤) · 极光续命")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46545_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限浪波 (全屏魔法/中伤) · 雪仇团减")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46546_5", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("极限浪波 (死刑魔法/中伤) · 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_44487_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("混合爆破 (全屏魔法/中伤) · 光之心魔法团减")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_48639_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑物理/低伤) · 极光续命")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_48639_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击 (死刑物理/低伤) · 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46510_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限火蛇夺浪 (全屏魔法/致死) · 雪仇团减")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46585_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("立式火浪 (死刑魔法/高伤) · 铁壁减伤")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46586_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("立式水浪 (死刑魔法/致死) · 大星云减伤")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46586_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("立式水浪 (死刑魔法/致死) · 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_48639_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (死刑物理/中伤) · 伪装减伤")
            .UseCommand("mit.self.camouflage")
            .Confirm("camouflage", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46581_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("炽红返场 (全屏魔法/中伤) · 光之心魔法团减")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46578_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("水浪急转 (死刑魔法/中伤) · 极光续命")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46577_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("火浪急转 (死刑魔法/中伤) · 刚玉之心")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_48640_6", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击 (死刑物理/中伤) · 超火流星")
            .UseCommand("mit.self.superbolide");
    }
}
