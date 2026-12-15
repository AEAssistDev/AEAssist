using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.DarkKnight;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);

        plan.OnMechanic("p1_48039_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("开场换T普攻 (TankBuster/Physical/High) - 至黑之夜")
            .UseCommand("mit.self.blackest_night");
        plan.OnMechanic("p1_45956_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("魅亡之音 (Raidwide/Magical/High) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_48039_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("Boss 普攻 (TankBuster/Physical/Low) - 铁壁覆盖至硬核之声")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45951_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("硬核之声 (TankBuster/Magical/Lethal) - 献奉")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45951_1", TimelineAnchor.Impact, leadMs: 2200, windowMs: 2000)
            .Note("硬核之声 (TankBuster/Magical/Lethal) - 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45951_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("硬核之声 (TankBuster/Magical/Lethal) - 至黑之夜")
            .UseCommand("mit.self.blackest_night");
        plan.OnMechanic("p1_48039_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("Boss 普攻 (TankBuster/Physical/Low) - 暗影墙")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_48039_5", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("Boss 普攻 (TankBuster/Physical/Low) - 至黑之夜")
            .UseCommand("mit.self.blackest_night");
        plan.OnMechanic("p1_48039_6", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("Boss 普攻 (TankBuster/Physical/Low) - 行尸走肉")
            .UseCommand("mit.self.living_dead");
        plan.OnMechanic("p1_45926_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("施虐的尖啸 (Raidwide/Magical/High) - 暗黑布道")
            .UseCommand("mit.party.dark_missionary")
            .Confirm("dark-missionary", timeoutMs: 4000, phaseBound: true);
    }
}
