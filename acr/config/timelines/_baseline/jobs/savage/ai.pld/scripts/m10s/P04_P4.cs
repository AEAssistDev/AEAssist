using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.Paladin;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 22397, 37397);
        plan.AllowBurstWindow("p4", 82397, 90397);
        plan.AllowBurstWindow("p4", 142397, 157397);

        plan.OnMechanic("p4_46545_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限浪波 (魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_46546_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限浪波 (魔法死刑) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_44487_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("混合爆破 (中伤魔法全屏) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46546_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限浪波 (魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_46546_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限浪波 (魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_44487_3", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("混合爆破 (中伤魔法全屏) - 武装戍卫")
            .UseCommand("mit.party.passage_of_arms")
            .Confirm("passage-of-arms", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46546_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限浪波 (魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_46546_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限浪波 (中伤魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_46546_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限浪波 (魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_48639_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_48640_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 壁垒")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_48639_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_48640_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_48639_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_48640_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_48639_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_48640_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_48639_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_48640_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p4_46510_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限火蛇夺浪 (致命魔法全屏) - 神圣幕帘")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46511_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限水蛇夺浪 (高伤魔法全屏) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_48639_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_46585_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("立式火浪 (高伤魔法死刑) - 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46586_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("立式水浪 (致命魔法死刑) - 守护者")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46586_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("立式水浪 (致命魔法死刑) - 圣盾阵叠减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_48639_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (中伤物理平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_48639_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (中伤物理平A) - 壁垒")
            .UseCommand("mit.self.bulwark")
            .Confirm("bulwark", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_46577_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("火浪急转 (中伤魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p4_48640_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (中伤物理平A) - 神圣领域无敌")
            .UseCommand("mit.self.hallowed_ground");
        plan.OnMechanic("p4_48639_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理平A) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
    }
}
