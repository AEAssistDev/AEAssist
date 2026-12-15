using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Gunbreaker;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5_000, 20_000);
        plan.AllowBurstWindow("p1", 65_000, 73_000);
        plan.AllowBurstWindow("p1", 125_000, 140_000);

        plan.OnMechanic("p1", "p1_18808_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 攻击 #1（开场平A死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_18864_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 流体摆动 #1（顺劈死刑交伪装）")
            .UseCommand("mit.self.camouflage")
            .Confirm("camouflage", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_18808_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 攻击 #2（双T平A高压交铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_18808_3", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P1 攻击 #3（双体平A交星云）")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_18809_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 攻击（手部平A叠极光抬血）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_18809_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 攻击（手部平A交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_18864_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 流体摆动 #2（双体同劈前开超火流星）")
            .UseCommand("mit.self.superbolide");

        plan.OnMechanic("p1", "p1_18870_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 万变水波（致命连续扇形交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_18808_7", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 攻击 #7（双体平A交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_18471_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 排水（拉水连线魔法伤害交极光）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_18470_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 倾泻 #2（致命魔法AOE交光之心）")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_18484_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 阿尔法之剑（麻将期击退开亲疏自行）")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_18810_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 尾段攻击（物理死刑交伪装）")
            .UseCommand("mit.self.camouflage")
            .Confirm("camouflage", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_18811_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 尾段攻击（物理死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
    }
}
