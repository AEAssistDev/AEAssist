using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M12S.Monk;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 34849, 54849);
        plan.AllowBurstWindow("p2", 94849, 102849);
        plan.AllowBurstWindow("p2", 154849, 174849);

        plan.OnMechanic("p2_46295_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("补天之手 (全屏AOE/致命 · 真言)")
            .UseCommand("mit.party.mantra")
            .Confirm("mantra", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46237_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("极饿伸展 (全屏AOE/致命 · 金刚极意)")
            .UseCommand("mit.self.riddle_of_earth")
            .Confirm("riddle-of-earth", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_44489_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("喋血 (全屏AOE/致命 · 真言)")
            .UseCommand("mit.party.mantra")
            .Confirm("mantra", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47559_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("追猎重击 (击退/中伤 · 亲疏自行)")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);
    }
}
