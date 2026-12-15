using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Samurai;

public sealed class P05_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 73_898, 88_898);
        plan.AllowBurstWindow("p4", 133_898, 141_898);
        plan.AllowBurstWindow("p4", 193_898, 208_898);
        plan.AllowBurstWindow("p4", 253_898, 261_898);

        plan.OnMechanic("p4_47858_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 高伤全团AOE（交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_49746_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 物理平A4（交牵制覆盖坦克平A）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47884_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 魔法致命死刑1（交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47861_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 魔法致命死刑2（交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47864_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 致命多段AOE（交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47884_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 魔法致命死刑3（交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_49744_10", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 物理平A10（交牵制覆盖坦克平A）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47850_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 致命全团AOE（交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47884_7", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 魔法致命死刑7（交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47868_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 致命多段分摊（交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47884_10", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 魔法致命死刑10（交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47868_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 致命多段分摊2（交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_49744_17", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 物理平A17（交牵制覆盖坦克平A）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47875_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 末段致命全团AOE（交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
    }
}
