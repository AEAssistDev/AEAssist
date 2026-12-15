using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Warrior;

public sealed class P03_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 46417, 61417);
        plan.AllowBurstWindow("p2", 106417, 114417);
        plan.AllowBurstWindow("p2", 166417, 168746);

        plan.OnMechanic("p2_49740_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 终末双腕（开场致命死刑开原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47804_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 遗弃末世（致命全团AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_49746_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 攻击（高伤平A段开复仇）")
            .UseCommand("mit.self.vengeance")
            .Confirm("vengeance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47809_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 咏唱危机·散碎（首轮死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47810_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 咏唱危机·波动（首轮给搭档原初的闪光）")
            .UseCommand("mit.ally.nascent_flash")
            .Confirm("nascent-flash", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47831_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 过去终结（高伤死刑开战栗抬血线）")
            .UseCommand("mit.self.thrill")
            .Confirm("thrill-of-battle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47810_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 咏唱危机·波动（中段死刑开原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47810_7", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 咏唱危机·波动（末段死刑开原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47805_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 制裁之光（致命全团AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_49746_5", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 攻击（收尾平A高伤开原初的血气）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_49746_6", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 攻击（破坏之翼前平A开战栗抬血线）")
            .UseCommand("mit.self.thrill")
            .Confirm("thrill-of-battle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47823_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 破坏之翼（致命死刑开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47823_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 破坏之翼（致命死刑补原初的血气）")
            .UseCommand("mit.self.bloodwhetting");
        plan.OnMechanic("p2_49740_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P2 终末双腕（转场前致命死刑开死斗硬吃）")
            .UseCommand("mit.self.holmgang");
    }
}
