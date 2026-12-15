using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Gunbreaker;

public sealed class P06_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 29_052, 37_052);
        plan.AllowBurstWindow("p5", 82_235, 97_235);

        plan.OnMechanic("p5", "p5_11143_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 魔导核爆（开场全屏AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_11129_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 吸附式以太炸弹 #1（死刑前置极光自保）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_11131_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 追踪射线 #1（致命魔法死刑叠极光）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_11131_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 追踪射线 #1（致命魔法死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_11289_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 火狱之锁（死刑交石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_11129_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 吸附式以太炸弹 #2（连死刑前开超火流星）")
            .UseCommand("mit.self.superbolide");

        plan.OnMechanic("p5", "p5_11092_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 寒风之啸（一运尾段致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_11130_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 引爆吸附式炸弹 #2（致命死刑交星云）")
            .UseCommand("mit.self.nebula")
            .Confirm("nebula", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_11130_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 引爆吸附式炸弹 #2（致命死刑叠极光抬血）")
            .UseCommand("mit.self.aurora")
            .Confirm("aurora", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_11131_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 追踪射线 #2（致命死刑交铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_11131_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 追踪射线 #2（致命死刑叠石之心）")
            .UseCommand("mit.self.heart_of_corundum")
            .Confirm("heart-of-stone", timeoutMs: 4000, phaseBound: true);
    }
}
