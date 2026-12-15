using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Warrior;

public sealed class P05_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 32347, 40347);
        plan.AllowBurstWindow("p3", 92347, 100976);
        plan.AllowBurstWindow("p3", 212347, 227347);

        plan.OnMechanic("p3_9941_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 夷为平地（落地致命死刑开死斗硬吃）")
            .UseCommand("mit.self.holmgang");
        plan.OnMechanic("p3_9943_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 风暴之翼（高伤死刑开战栗抬血线）")
            .UseCommand("mit.self.thrill");
        plan.OnMechanic("p3_9941_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 夷为平地（二轮致命死刑开原初的直觉）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_9942_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 十亿核爆（天地转场致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal");
        plan.OnMechanic("p3_9940_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 核爆吐息（高伤死刑开原初的直觉）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_9943_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 风暴之翼（黑炎后高伤死刑开复仇）")
            .UseCommand("mit.self.vengeance");
        plan.OnMechanic("p3_9941_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 夷为平地（三轮致命死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_9941_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 夷为平地（三轮致命死刑补原初的直觉）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_9942_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 十亿核爆（天崩后致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal");
        plan.OnMechanic("p3_9940_5", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 核爆吐息（群龙前高伤死刑开原初的直觉）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_9920_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 陨石流（连击点名多段AOE交摆脱护盾）")
            .UseCommand("mit.party.shake_it_off");
        plan.OnMechanic("p3_9942_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 十亿核爆（尾声致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_9941_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 夷为平地（四轮致命死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_9941_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 夷为平地（四轮致命死刑补原初的直觉）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
    }
}
