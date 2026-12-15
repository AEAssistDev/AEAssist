using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M12S.Paladin;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.AllowBurstWindow("p1", 125000, 140000);
        plan.AllowBurstWindow("p1", 185000, 193000);

        plan.OnMechanic("p1_46295_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("补天之手 (致命魔法全屏) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46291_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (魔法平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_46230_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命灾变 (高伤魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_46232_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命灾变 (致命魔法死刑) - 守护者")
            .UseCommand("mit.self.sentinel")
            .Confirm("sentinel", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46232_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命灾变 (致命魔法死刑) - 圣盾阵叠减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_46291_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (中伤魔法平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_46254_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("细胞轰炸 (致命魔法全屏) - 神圣幕帘")
            .UseCommand("mit.party.divine_veil")
            .Confirm("divine-veil", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46294_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("脏腑爆裂 (致命魔法死刑) - 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46294_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("脏腑爆裂 (致命魔法死刑) - 圣盾阵叠减")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_46295_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("补天之手 (致命魔法全屏) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46291_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (魔法平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_46291_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (魔法平A) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p1_46291_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (魔法平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_46291_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (魔法平A) - 掩护救场")
            .UseCommand("mit.ally.cover");
        plan.OnMechanic("p1_46291_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (中伤魔法平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_46291_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (中伤魔法平A) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p1_46291_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (魔法平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_46260_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("细胞爆炸 (高伤魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_46263_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("细胞变异 (魔法死刑) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p1_46260_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("细胞爆炸 (高伤魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_46259_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("细胞变异 (魔法死刑) - 干预支援搭档")
            .UseCommand("mit.ally.intervention");
        plan.OnMechanic("p1_46260_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("细胞爆炸 (高伤魔法死刑) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_46291_10", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (中伤魔法平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
        plan.OnMechanic("p1_47558_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("溅血 (高伤魔法全屏) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46291_11", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (魔法平A) - 圣盾阵")
            .UseCommand("mit.self.sheltron");
    }
}
