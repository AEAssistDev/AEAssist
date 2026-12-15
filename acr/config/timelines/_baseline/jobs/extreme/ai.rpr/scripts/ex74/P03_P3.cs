using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Reaper;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.HoldBurstWindow("p3", 28344, 34163);
        plan.AllowBurstWindow("p3", 34163, 54163);
        plan.AllowBurstWindow("p3", 91778, 99778);
        plan.AllowBurstWindow("p3", 154163, 164075);

        plan.OnMechanic("p3_45680_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("无控急行 (全屏物理致死AOE · 神秘纹护盾回复)")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45693_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("以太射线 (死刑魔法低伤 · 神秘纹护盾)")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45645_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("无尽狂奔 (全屏物理致死AOE · 牵制减伤)")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45699_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("冲击波 (全屏魔法高伤AOE · 神秘纹护盾回复)")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);
    }
}
