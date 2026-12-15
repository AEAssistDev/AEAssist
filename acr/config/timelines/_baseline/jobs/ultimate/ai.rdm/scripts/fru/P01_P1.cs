using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Fru.RedMage;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 25000);
        plan.AllowBurstWindow("p1", 125000, 145000);

        plan.OnMechanic("p1_40170_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 首次光焰圆光（幻影光轮后全屏AOE交昏乱）")
            .UseCommand("mit.party.addle");

        plan.OnMechanic("p1_40170_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 二次光焰圆光（连线击退后全屏AOE交抗魔振奋）")
            .UseCommand("mit.party.magick_barrier");
    }
}
