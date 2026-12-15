using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Warrior;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 10607, 17636);
        plan.AllowBurstWindow("p6", 65472, 73472);
        plan.AllowBurstWindow("p6", 130607, 145607);
        plan.AllowBurstWindow("p6", 185472, 193472);
        plan.AllowBurstWindow("p6", 250607, 265607);

        plan.OnMechanic("p6_50771_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 魔击（首轮致命坦克连击开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_50771_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 魔击（首轮致命坦克连击补原初的血气）")
            .UseCommand("mit.self.bloodwhetting");
        plan.OnMechanic("p6_47954_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 致命死刑（中段连续死刑开原初的血气）")
            .UseCommand("mit.self.bloodwhetting");
        plan.OnMechanic("p6_47954_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 致命死刑（中段连续死刑开死斗硬吃）")
            .UseCommand("mit.self.holmgang");
        plan.OnMechanic("p6_50771_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 魔击（二轮致命坦克连击开复仇）")
            .UseCommand("mit.self.vengeance")
            .Confirm("vengeance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_47939_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 高伤死刑（机制期死刑开原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_47937_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 高伤多段AOE（机制期全团伤害交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_50771_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 魔击（三轮致命坦克连击开原初的血气）")
            .UseCommand("mit.self.bloodwhetting");
        plan.OnMechanic("p6_47955_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 致命死刑（后段连续死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_47955_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 致命死刑（后段连续死刑补原初的血气）")
            .UseCommand("mit.self.bloodwhetting");
        plan.OnMechanic("p6_50771_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 魔击（四轮致命坦克连击开战栗抬血线）")
            .UseCommand("mit.self.thrill")
            .Confirm("thrill-of-battle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_47925_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 致命全团AOE（究极连发前交摆脱护盾）")
            .UseCommand("mit.party.shake_it_off")
            .Confirm("shake-it-off", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_47929_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 致命全团AOE（究极连发阶段交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
    }
}
