using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M11S.Sage;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 48497, 68497);

        plan.OnMechanic("p2_46101_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("重彗星 (Raidwide/Medium) · 坚角清汁全团减伤")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p2_46107_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("重打击 (Raidwide/High) · 整体论群盾+10%群减")
            .UseCommand("mit.party.holos");
        plan.OnMechanic("p2_46085_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("彗星后平A (TankBuster/Low) · 白牛清汁单体减伤")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p2_46086_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("天顶的主宰 (Raidwide/Lethal) · 坚角清汁强力群减")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p2_46085_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("天顶后平A (TankBuster/Low) · 混合强化受疗")
            .UseCommand("mit.ally.krasis");
        plan.OnMechanic("p2_47082_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("统治的战舞 (Raidwide/High) · 哲学增疗与全团HOT")
            .UseCommand("mit.party.philosophia");
        plan.OnMechanic("p2_46116_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("霸王飓风 (MultiHit/High) · 泛海马全团多层盾")
            .UseCommand("mit.party.panhaima");
        plan.OnMechanic("p2_46085_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("战舞后平A (TankBuster/Low) · 白牛清汁稳血")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p2_46107_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("重打击连续波 (Raidwide/High) · 坚角清汁覆盖两轮重打击")
            .UseCommand("mit.party.kerachole");
    }
}
