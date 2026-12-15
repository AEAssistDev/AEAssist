using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.Monk;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 30386, 50386);
        plan.AllowBurstWindow("p2", 90386, 94889);

        plan.OnMechanic("p2_46540_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("惊涛骇浪 (击退/中伤 · 亲疏自行)")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_44486_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("深海冲击 (物理死刑/致命 · 牵制)")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47050_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限炫技 (全屏AOE/致命 · 真言)")
            .UseCommand("mit.party.mantra")
            .Confirm("mantra", timeoutMs: 4000, phaseBound: true);
    }
}
