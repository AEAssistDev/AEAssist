using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Sage;

public sealed class P05_P5Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey KrasisKey = new("krasis");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 16718, 36718);
        plan.AllowBurstWindow("p5", 136718, 156718);

        plan.OnMechanic("p5_45706_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 脱轨捶打三连（TankBuster/Lethal）：输血护盾吸收多段物理死刑")
            .UseCommand("mit.ally.haima");
        plan.OnMechanic("p5_45707_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 脱轨捶打终结击（TankBuster/Lethal）：若混合就绪则接混合加速主坦抬血")
            .Run(InvokeKrasisIfReady);
        plan.OnMechanic("p5_45669_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("掉落第一次（Raidwide/High）：开启坚角清汁覆盖高伤物理AOE")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p5_45669_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("掉落第二次连续技（MultiHit/High）：施放整体论提供团盾与10%减伤")
            .UseCommand("mit.party.holos")
            .Confirm("holos", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_45715_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 雷电爆发（TankBuster/Lethal）：使用白牛清汁单减保坦")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p5_45669_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("掉落第三次（MultiHit/Low）：预铺泛输血缓冲后续连击与平A")
            .UseCommand("mit.party.panhaima");
        plan.OnMechanic("p5_45707_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("第二轮脱轨捶打（TankBuster/Lethal）：若混合就绪则给主坦挂混合提升治疗收益")
            .Run(InvokeKrasisIfReady);
        plan.OnMechanic("p5_45681_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("终盘雷转质射线（TankBuster/High）：施放白牛清汁单减")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p5_45666_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("终盘雷光一闪（TankBuster/High）：输血护盾兜底高伤魔法死刑")
            .UseCommand("mit.ally.haima");
    }

    private static void InvokeKrasisIfReady(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (FrameQuery.ActionReadyForExplicitTarget(in frame, KrasisKey))
            ctx.InvokeCommand("mit.ally.krasis");
    }
}
