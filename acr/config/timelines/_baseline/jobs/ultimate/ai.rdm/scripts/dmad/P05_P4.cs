using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.RedMage;

public sealed class P05_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 73898, 93898);
        plan.AllowBurstWindow("p4", 133898, 141898);
        plan.AllowBurstWindow("p4", 193898, 213898);
        plan.AllowBurstWindow("p4", 253898, 261898);

        plan.OnMechanic("p4_47858_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 开幕高压魔法AOE（交抗魔振奋）")
            .UseCommand("mit.party.magick_barrier");

        plan.OnMechanic("p4_47864_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 连续多段致命魔法AOE（交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p4_47850_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 中段全屏致命魔法AOE（交抗魔振奋）")
            .UseCommand("mit.party.magick_barrier");

        plan.OnMechanic("p4_47868_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 末段多段致命魔法AOE（交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p4_47875_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 转场前连续致命魔法AOE（交抗魔振奋覆盖）")
            .UseCommand("mit.party.magick_barrier");
    }
}
