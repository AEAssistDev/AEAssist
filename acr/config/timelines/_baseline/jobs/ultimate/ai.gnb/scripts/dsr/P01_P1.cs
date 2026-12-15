using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dsr.Gunbreaker;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5_000, 20_000);
        plan.AllowBurstWindow("p1", 65_000, 73_000);
        plan.HoldBurstWindow("p1", 101_891, 152_528);
        plan.AllowBurstWindow("p1", 152_528, 167_528);
        plan.AllowBurstWindow("p1", 185_000, 193_000);

        plan.OnMechanic("p1", "p1_25531_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 攻击 #1（开场平A死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_25541_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 阿斯卡隆之威 #1（顺劈死刑交铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_25565_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 穿天（雷枪期分摊魔法伤害交光之心）")
            .UseCommand("mit.party.heart_of_light");

        plan.OnMechanic("p1", "p1_25299_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 圣光剑舞（雷枪期死刑交星云）")
            .UseCommand("mit.self.nebula");

        plan.OnMechanic("p1", "p1_25542_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 古代爆震 #1（落地致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal");

        plan.OnMechanic("p1", "p1_25531_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 攻击 #2（天踵前平A补极光）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_25543_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 天踵（致命物理死刑交伪装）")
            .UseCommand("mit.self.camouflage")
            .Confirm("camouflage", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_25543_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 天踵（致命物理死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_25541_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 阿斯卡隆之威 #2（天踵后顺劈开超火流星）")
            .UseCommand("mit.self.superbolide");

        plan.OnMechanic("p1", "p1_25554_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 邪龙目光（圣杖期间死刑交铁壁）")
            .UseCommand("mit.self.rampart");

        plan.OnMechanic("p1", "p1_25553_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 龙眼之邪（圣杖期间死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum");

        plan.OnMechanic("p1", "p1_25577_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 神圣彗星 #1/#2（陨石击退前开亲疏自行双覆盖）")
            .UseCommand("util.anti_kb");

        plan.OnMechanic("p1", "p1_25534_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 万物终结（致命全屏AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_26377_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 灭绝之诗（转场前致命魔法AOE交光之心）")
            .UseCommand("mit.party.heart_of_light")
            .Confirm("heart-of-light", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_26416_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 尾段攻击（死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
    }
}
