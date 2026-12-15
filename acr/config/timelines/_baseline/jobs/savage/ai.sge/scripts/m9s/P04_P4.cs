using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.Sage;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 74607, 94607);
        plan.AllowBurstWindow("p4", 194607, 214607);

        plan.OnMechanic("p4_45963_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("掉落 (TankBuster/Medium) · 白牛清汁单体减伤")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p4_45956_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("魅亡之音 (Raidwide/High) · 坚角清汁全团减伤")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p4_45956_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("魅亡之音 (Raidwide/High) · 整体论群盾+10%群减")
            .UseCommand("mit.party.holos");
        plan.OnMechanic("p4_47048_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("转阶段前平A (TankBuster/Low) · 白牛清汁稳血")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p4_45926_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("施虐的尖啸 (Raidwide/High) · 坚角清汁全团减伤")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p4_45933_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("全场杀伤 (Raidwide/High) · 哲学增疗与全团HOT")
            .UseCommand("mit.party.philosophia");
        plan.OnMechanic("p4_45936_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命的闭幕曲 (Raidwide/Lethal) · 坚角清汁强力群减")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p4_45978_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("血棘鞭打 (TankBuster/Low) · 混合强化受疗")
            .UseCommand("mit.ally.krasis");
        plan.OnMechanic("p4_45982_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("音速流散 (Raidwide/High) · 泛海马全团多层盾兼顾后续音速集聚")
            .UseCommand("mit.party.panhaima");
        plan.OnMechanic("p4_47235_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("音速流散死刑 (TankBuster/Lethal) · 白牛清汁单减抬血")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p4_45983_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("音速集聚 (Raidwide/High) · 坚角清汁全团减伤")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p4_47235_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("音速流散死刑 (TankBuster/Lethal) · 海马单体多层盾")
            .UseCommand("mit.ally.haima");
        plan.OnMechanic("p4_45985_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("血锁牢狱 (Raidwide/High) · 整体论群盾+10%群减")
            .UseCommand("mit.party.holos");
        plan.OnMechanic("p4_47048_9", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("终盘平A (TankBuster/Low) · 混合强化受疗")
            .UseCommand("mit.ally.krasis");
        plan.OnMechanic("p4_45987_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("爆炸死刑 (TankBuster/High) · 白牛清汁单体减伤")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p4_45955_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("粗暴之雨 (Raidwide/Medium) · 坚角清汁收尾减伤")
            .UseCommand("mit.party.kerachole");
    }
}
