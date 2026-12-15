using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.Paladin;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 0, 3497);
        plan.AllowBurstWindow("p3", 55497, 70497);
        plan.AllowBurstWindow("p3", 115497, 123497);

        plan.OnMechanic("p3_46585_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("立式火浪 (高伤魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_46586_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("立式水浪 (致命魔法死刑) - 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46586_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("立式水浪 (致命魔法死刑) - 圣盾阵叠减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_48640_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_48639_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p3_46521_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("斗志昂扬 (高伤魔法全屏) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_48639_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_48640_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p3_45953_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("火蛇夺浪 (高伤魔法全屏) - 武装戍卫")
            .UseCommand("mit.party.passage_of_arms")
            .Confirm("passage-of-arms", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_48640_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_48639_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p3_48640_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_48639_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p3_48640_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 掩护救场")
            .UseCommand("mit.ally.cover");
        plan.OnMechanic("p3_46464_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("炽焰冲击 (物理死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_48639_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p3_48639_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_48640_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 壁垒")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_48639_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_47390_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("腾火踏浪 (高伤魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_47392_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("腾火踏浪 (中伤魔法死刑) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p3_47393_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("腾火踏浪 (高伤魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_48639_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (击退机制) - 亲疏自行防击退")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_48640_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_46538_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("火浪回切 (高伤魔法全屏) - 神圣幕帘")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_44486_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("深海冲击 (致命物理死刑) - 守护者")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_44486_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("深海冲击 (致命物理死刑) - 圣盾阵叠减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_48640_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (高伤物理平A) - 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_48640_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_48640_10", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p3_46564_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("腾水踏浪 (中伤魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
    }
}
