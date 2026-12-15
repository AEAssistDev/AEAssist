using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.Sage;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 25000);

        plan.OnMechanic("p1_48039_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("开场平A死刑 (TankBuster/High) · 提前海马护盾")
            .UseCommand("mit.ally.haima");
        plan.OnMechanic("p1_45956_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("魅亡之音 (Raidwide/High) · 坚角清汁群减与HOT")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p1_45951_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("硬核之声 (TankBuster/Lethal) · 白牛清汁单体10%减伤")
            .UseCommand("mit.ally.taurochole");
                plan.OnMechanic("p1_45942_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("共振波 (MultiHit/Medium) · 整体论群盾+10%群减")
            .UseCommand("mit.party.holos");
        plan.OnMechanic("p1_45926_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("施虐的尖啸 (Raidwide/High) · 转好即开坚角清汁")
            .UseCommand("mit.party.kerachole");
    }
}
