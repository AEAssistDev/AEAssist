using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Fru.RedMage;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4", "p4-end");

        plan.AllowBurstWindow("p4", 11808, 31808);
        plan.AllowBurstWindow("p4", 64068, 72068);
        plan.HoldBurstWindow("p4", 104891, 153733);
        plan.AllowBurstWindow("p4", 153733, 160516);
        plan.AllowBurstWindow("p4-end", 0, 10605);

        plan.OnMechanic("p4_40239_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 光与暗的龙诗（双体开幕致命AOE交抗魔振奋）")
            .UseCommand("mit.party.magick_barrier");

        plan.OnMechanic("p4_40250_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 首次无尽顿悟（死亡轮回后致命AOE交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p4_40229_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 时间结晶·神圣之翼（击退开沉稳咏唱防飞）")
            .UseCommand("util.anti_kb");

        plan.OnMechanic("p4_40250_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 二次无尽顿悟（狂暴前致命AOE交抗魔振奋）")
            .UseCommand("mit.party.magick_barrier");
    }
}
