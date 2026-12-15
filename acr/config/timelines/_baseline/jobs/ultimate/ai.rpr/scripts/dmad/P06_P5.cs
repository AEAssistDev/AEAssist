using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Reaper;

public sealed class P06_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5", "p5-end");

        plan.HoldBurstWindow("p5", 7_974, 17_605);
        plan.AllowBurstWindow("p5", 17_605, 37_605);
        plan.AllowBurstWindow("p5", 72_470, 80_470);
        plan.AllowBurstWindow("p5-end", 10_607, 17_636);

        plan.OnMechanic("p5", "p5_47892_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 致命全屏AOE #1（双神起手开神秘纹）")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_50069_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 中段全屏AOE（开神秘纹自保）")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_49746_6", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 攻击 #6（物理死刑交牵制）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p5", "p5_49738_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 扑腾腾究极 #2（尾段致命全屏AOE交神秘纹）")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);
    }
}
