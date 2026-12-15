using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Sage;

public sealed class P04_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3", "p3-end");

        plan.AllowBurstWindow("p3", 0, 4071);
        plan.AllowBurstWindow("p3", 104071, 124071);

        plan.OnMechanic("p3_31573_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 你好，世界（开场致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p3_31744_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 攻击（第1轮高伤普攻交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p3_31574_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 严重错误：同步（第1次传毒爆破交整体论）")
            .UseCommand("mit.party.holos")
            .Confirm("holos", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_31575_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 严重错误：上溢（第2次传毒爆破交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p3_31744_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 攻击（第2轮高伤普攻交输血）")
            .UseCommand("mit.ally.haima")
            .Confirm("haima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_31574_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 严重错误：同步（第3次传毒爆破交智慧之爱）")
            .UseCommand("mit.party.philosophia")
            .Confirm("philosophia", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_31744_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 攻击（第4轮后高伤普攻交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p3_31588_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 严重错误（小电视前致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
    }
}
