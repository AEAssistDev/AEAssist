using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.DarkKnight;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 14607, 22607);
        plan.AllowBurstWindow("p4", 74607, 89607);
        plan.AllowBurstWindow("p4", 134607, 142607);
        plan.AllowBurstWindow("p4", 194607, 209607);

        plan.OnMechanic("p4_45956_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("魅亡之音 (Raidwide/Magical/High) - 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47048_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("Boss 魔法普攻 (TankBuster/Magical/Low) - 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47048_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("Boss 魔法普攻 (TankBuster/Magical/Low) - 暗影墙")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_48039_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("Boss 物理普攻 (TankBuster/Physical/Low) - 行尸走肉")
            .UseCommand("mit.self.living_dead");
        plan.OnMechanic("p4_45933_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("全场杀伤 (Raidwide/Magical/High) - 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_45936_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命的闭幕曲 (Raidwide/Magical/Lethal) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_45982_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("音速流散 (Raidwide/Magical/High) - 暗黑布道")
            .UseCommand("mit.party.dark_missionary")
            .Confirm("dark-missionary", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47235_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("音速流散 (TankBuster/Magical/Lethal) - 献奉")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_45979_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("血棘鞭打 (TankBuster/Magical/Low) - 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47235_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("音速流散 (TankBuster/Magical/Lethal) - 至黑之夜")
            .UseCommand("mit.self.blackest_night");
        plan.OnMechanic("p4_47235_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("音速流散 (TankBuster/Magical/Lethal) - 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47235_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("音速流散 (TankBuster/Magical/Lethal) - 至黑之夜")
            .UseCommand("mit.self.blackest_night");
        plan.OnMechanic("p4_45985_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("血锁牢狱 (Raidwide/Magical/High) - 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_45987_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("爆炸 (TankBuster/Magical/High) - 至黑之夜")
            .UseCommand("mit.self.blackest_night");
        plan.OnMechanic("p4_47048_10", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("Boss 魔法普攻 (TankBuster/Magical/Low) - 献奉")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
    }
}
