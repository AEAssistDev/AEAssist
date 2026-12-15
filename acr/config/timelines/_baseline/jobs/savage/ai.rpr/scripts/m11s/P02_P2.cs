using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M11S.Reaper;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 48497, 68497);
        plan.AllowBurstWindow("p2", 108497, 116497);

        plan.OnMechanic("p2_46101_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("重彗星 (全屏魔法中伤) → 神秘纹护盾与群体回血")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46086_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("天顶的主宰 (全屏致命物理AOE) → 牵制降伤")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46086_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("天顶的主宰 (全屏致命物理AOE) → 神秘纹护盾与群体回血")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46107_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("重打击 (全屏物理高伤) → 神秘纹护盾与群体回血")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);
    }
}
