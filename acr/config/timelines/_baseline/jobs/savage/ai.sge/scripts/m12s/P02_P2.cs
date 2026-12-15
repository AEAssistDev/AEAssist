using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M12S.Sage;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 34849, 54849);
        plan.AllowBurstWindow("p2", 154849, 174849);

        plan.OnMechanic("p2_46251_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("分裂灾变 (TankBuster/Lethal) · 白牛清汁单体10%减伤")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p2_46295_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("补天之手 (Raidwide/Lethal) · 坚角清汁强力群减")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p2_46237_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极饿伸展 (Raidwide/Lethal) · 泛海马全团多层盾")
            .UseCommand("mit.party.panhaima");
        plan.OnMechanic("p2_47558_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("溅血 (Raidwide/High) · 坚角清汁全团减伤")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p2_46230_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命灾变第一击 (TankBuster/High) · 海马单体多层盾")
            .UseCommand("mit.ally.haima");
        plan.OnMechanic("p2_46232_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("致命灾变终击 (TankBuster/Lethal) · 白牛清汁单体10%减伤")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p2_44489_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("喋血第一波 (Raidwide/Lethal) · 坚角清汁强力群减")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p2_46293_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("细胞轰炸 (Raidwide/High) · 哲学增疗与全团HOT稳血")
            .UseCommand("mit.party.philosophia");
        plan.OnMechanic("p2_44489_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("喋血第二波 (Raidwide/Lethal) · 整体论群盾+10%群减")
            .UseCommand("mit.party.holos");
        plan.OnMechanic("p2_47559_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("追猎重击 (Knockback/Medium) · 沉稳咏唱防击退")
            .UseCommand("util.anti_kb");
    }
}
