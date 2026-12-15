using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M11S.Monk;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 48497, 68497);
        plan.AllowBurstWindow("p2", 108497, 116497);

        plan.OnMechanic("p2_46107_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("重打击 (物理全屏AOE/高伤 · 牵制)")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46086_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("天顶的主宰 (全屏AOE/致命 · 真言)")
            .UseCommand("mit.party.mantra")
            .Confirm("mantra", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46116_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("霸王飓风 (多段AOE/高伤 · 金刚极意)")
            .UseCommand("mit.self.riddle_of_earth")
            .Confirm("riddle-of-earth", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46107_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("重打击 (物理全屏AOE/高伤 · 牵制)")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
    }
}
