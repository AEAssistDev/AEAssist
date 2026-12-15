using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M12S.DarkKnight;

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
            .Note("补天之手 (Raidwide/Magical/Lethal) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46291_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("Boss 魔法普攻 (TankBuster/Magical/Low) - 至黑之夜")
            .UseCommand("mit.self.blackest_night");
        plan.OnMechanic("p1_46230_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命灾变 第一段 (TankBuster/Magical/High) - 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46230_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命灾变 第二段 (TankBuster/Magical/High) - 暗影墙")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46232_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("致命灾变 终结 (TankBuster/Magical/Lethal) - 献奉")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46291_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("Boss 魔法普攻 (TankBuster/Magical/Medium) - 行尸走肉")
            .UseCommand("mit.self.living_dead");
        plan.OnMechanic("p1_46254_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("细胞轰炸 (Raidwide/Magical/Lethal) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46294_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("脏腑爆裂 (TankBuster/Magical/Lethal) - 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46295_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("补天之手 (Raidwide/Magical/Lethal) - 暗黑布道")
            .UseCommand("mit.party.dark_missionary")
            .Confirm("dark-missionary", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46260_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("细胞爆炸 第一段 (TankBuster/Magical/High) - 铁壁覆盖三连")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46260_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("细胞爆炸 (TankBuster/Magical/High) - 献奉")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_46259_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("细胞变异 (TankBuster/Magical/Low) - 暗影墙")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_47558_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("溅血 (Raidwide/Magical/High) - 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
    }
}
