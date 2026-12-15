using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.Warrior;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);

        plan.OnMechanic("p1_48039_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("开场平A换坦 (高伤物理死刑) · 复仇提前覆罩")
            .UseCommand("mit.self.vengeance")
            .Confirm("vengeance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45956_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("魅亡之音 (全屏魔法AOE) · 雪仇团减")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45951_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("硬核之声 (致死二连魔法死刑) · 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45951_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("硬核之声 (致死二连魔法死刑) · 原初的血气")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_48039_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("共振波前平A · 战栗抬血线与承疗")
            .UseCommand("mit.self.thrill")
            .Confirm("thrill-of-battle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_48039_6", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("粗暴之雨后平A · 原初的血气稳血")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_45926_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("施虐的尖啸 (全屏魔法AOE) · 摆脱团队护盾")
            .UseCommand("mit.party.shake_it_off")
            .Confirm("shake-it-off", timeoutMs: 4000, phaseBound: true);
    }
}
