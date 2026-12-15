using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.RedMage;

public sealed class P08_P7Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p7");

        plan.HoldBurstWindow("p7", 0, 58324);
        plan.AllowBurstWindow("p7", 58324, 78324);
        plan.AllowBurstWindow("p7", 92403, 100403);
        plan.AllowBurstWindow("p7", 152403, 160403);
        plan.AllowBurstWindow("p7", 178324, 198324);
        plan.AllowBurstWindow("p7", 212403, 220403);
        plan.AllowBurstWindow("p7", 272403, 280403);
        plan.AllowBurstWindow("p7", 298324, 318324);

        plan.OnMechanic("p7_31649_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 阿尔法开场·宇宙记忆（致命全屏AOE交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p7_31656_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 首次宇宙龙炎（踩塔分摊致命AOE交抗魔振奋）")
            .UseCommand("mit.party.magick_barrier");

        plan.OnMechanic("p7_31658_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 二次波动炮（十万伏特分摊致命AOE交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p7_31670_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 首次魔数（连环致命AOE交抗魔振奋）")
            .UseCommand("mit.party.magick_barrier");

        plan.OnMechanic("p7_31670_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 二次魔数（连环致命AOE交昏乱）")
            .UseCommand("mit.party.addle");
    }
}
