using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M12S.Monk;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 34849, 54849);
        plan.AllowBurstWindow("p3", 94849, 102849);
        plan.AllowBurstWindow("p3", 154849, 174849);
        plan.AllowBurstWindow("p3", 214849, 222849);
        plan.AllowBurstWindow("p3", 274849, 294849);
        plan.AllowBurstWindow("p3", 334849, 342849);
        plan.AllowBurstWindow("p3", 394849, 414849);
        plan.AllowBurstWindow("p3", 454849, 462849);
        plan.AllowBurstWindow("p3", 514849, 534849);
        plan.AllowBurstWindow("p3", 574849, 582849);
        plan.AllowBurstWindow("p3", 634849, 654849);
        plan.AllowBurstWindow("p3", 694849, 700849);

        plan.OnMechanic("p3_46376_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("境中奇焰 (全屏AOE/致命 · 金刚极意)")
            .UseCommand("mit.self.riddle_of_earth")
            .Confirm("riddle-of-earth", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46367_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理死刑/高伤 · 牵制)")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46304_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("强力魔法 (多段AOE/高伤 · 真言)")
            .UseCommand("mit.party.mantra")
            .Confirm("mantra", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46367_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理死刑/中伤 · 牵制)")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46376_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("境中奇焰 (全屏AOE/致命 · 真言)")
            .UseCommand("mit.party.mantra")
            .Confirm("mantra", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46369_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("双重飞踢 (物理死刑/致命 · 牵制)")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46345_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("境中奇梦 (全屏AOE/致命 · 金刚极意)")
            .UseCommand("mit.self.riddle_of_earth")
            .Confirm("riddle-of-earth", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46322_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("林德布鲁姆陨石 (全屏AOE/致命 · 真言)")
            .UseCommand("mit.party.mantra")
            .Confirm("mantra", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46367_27", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理死刑/中伤 · 牵制)")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46328_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("林德布鲁姆闪耀/震雷 (多段AOE/高伤 · 金刚极意)")
            .UseCommand("mit.self.riddle_of_earth")
            .Confirm("riddle-of-earth", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46345_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("境中奇梦 (全屏AOE/致命 · 真言)")
            .UseCommand("mit.party.mantra")
            .Confirm("mantra", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46367_40", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 (物理死刑/致命 · 牵制)")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
    }
}
