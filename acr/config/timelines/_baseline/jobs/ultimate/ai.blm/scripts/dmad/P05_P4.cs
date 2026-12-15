using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.BlackMage;

public sealed class P05_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 73898, 93898);
        plan.AllowBurstWindow("p4", 193898, 213898);

        plan.OnMechanic("p4_47861_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 高伤死刑点名（开魔罩自保）")
            .UseCommand("mit.self.manaward");
        plan.OnMechanic("p4_47864_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 连续魔法多段伤害（群体致命AOE交昏乱）")
            .UseCommand("mit.party.addle");
        plan.OnMechanic("p4_47868_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 后期魔法多段伤害（群体致命AOE交昏乱）")
            .UseCommand("mit.party.addle");
        plan.OnMechanic("p4_47884_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 后期连续死刑（开魔罩自保）")
            .UseCommand("mit.self.manaward");
    }
}
