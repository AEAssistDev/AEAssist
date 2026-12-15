using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.Sage;

public sealed class P07_P5Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 70606, 90606);
        plan.AllowBurstWindow("p5", 190606, 210606);

        plan.OnMechanic("p5_9964_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 无尽顿悟（第1次致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p5_9962_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 死亡轮回（第1次双坦死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p5_9962_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 死亡轮回（第2次双坦死刑交输血）")
            .UseCommand("mit.ally.haima")
            .Confirm("haima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_9964_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 无尽顿悟（第2次致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p5_9962_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 死亡轮回（第3次双坦死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p5_9964_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 无尽顿悟（第4次致命AOE交坚角清汁）")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p5_9963_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 死亡轮回（慢轴第4次死刑交白牛清汁）")
            .UseCommand("mit.ally.taurochole");
    }
}
