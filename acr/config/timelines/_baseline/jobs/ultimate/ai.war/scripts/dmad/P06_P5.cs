using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Warrior;

public sealed class P06_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5", "p5-end");

        plan.HoldBurstWindow("p5", 7974, 17605);
        plan.AllowBurstWindow("p5", 17605, 32605);
        plan.AllowBurstWindow("p5", 72470, 80470);
        plan.AllowBurstWindow("p5-end", 10607, 17636);

        plan.OnMechanic("p5_49746_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 攻击（合体开场平A开原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_47892_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 致命全团AOE（开场连续AOE交摆脱护盾）")
            .UseCommand("mit.party.shake_it_off")
            .Confirm("shake-it-off", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_47905_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 致命全团AOE（机制收尾致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal");
        plan.OnMechanic("p5_49746_5", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 攻击（中段平A开原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_49746_8", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 攻击（扑腾腾究极后平A开战栗抬血线）")
            .UseCommand("mit.self.thrill")
            .Confirm("thrill-of-battle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_49746_9", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 攻击（平A段给搭档原初的闪光）")
            .UseCommand("mit.ally.nascent_flash");
        plan.OnMechanic("p5_49738_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 扑腾腾究极（P5转场前致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal");
    }
}
