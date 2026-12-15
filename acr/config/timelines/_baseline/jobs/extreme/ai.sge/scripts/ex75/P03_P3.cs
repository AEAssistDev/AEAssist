using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Sage;

public sealed class P03_P3Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey KrasisKey = new("krasis");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 0, 13125);
        plan.AllowBurstWindow("p3", 113125, 133125);

        plan.OnMechanic("p3_50030_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("无光的世界八连（MultiHit/Medium）：开启泛输血覆盖多段魔法AOE")
            .UseCommand("mit.party.panhaima")
            .Confirm("panhaima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_49937_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 起手平A（TankBuster/Low）：给主坦施放白牛清汁")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p3_49972_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("至高无上第一次（Raidwide/High）：预开坚角清汁覆盖全屏高伤AOE")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p3_49937_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 中段攻击（TankBuster/Low）：若混合就绪则给主坦挂混合提升受疗")
            .Run(InvokeKrasisIfReady);
        plan.OnMechanic("p3_50046_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("暗影神圣（Raidwide/High）：开启整体论提供团盾与减伤")
            .UseCommand("mit.party.holos")
            .Confirm("holos", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_49984_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("回归重波动（Raidwide/Lethal）：开启坚角清汁减免致死全屏AOE")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p3_50048_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("零次元三连（MultiHit/High）：施放智慧之爱加强连续高伤团血恢复")
            .UseCommand("mit.party.philosophia");
        plan.OnMechanic("p3_49937_6", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("零次元后攻击（TankBuster/Medium）：对主坦使用白牛清汁单减")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p3_49937_7", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("核心熔毁前攻击（TankBuster/Low）：若混合就绪则对主坦挂混合")
            .Run(InvokeKrasisIfReady);
        plan.OnMechanic("p3_50042_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("核心熔毁八连（MultiHit/High）：提前开启坚角清汁覆盖多段高伤")
            .UseCommand("mit.party.kerachole");
        plan.OnMechanic("p3_50006_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("爆炸两轮连击（MultiHit/High）：开启泛输血覆盖前后两轮爆炸")
            .UseCommand("mit.party.panhaima")
            .Confirm("panhaima", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_50007_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("强爆炸第一次（TankBuster/Medium）：给承伤坦克套输血护盾")
            .UseCommand("mit.ally.haima");
        plan.OnMechanic("p3_50007_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("强爆炸第二次（TankBuster/Medium）：使用白牛清汁单减并抬血")
            .UseCommand("mit.ally.taurochole");
        plan.OnMechanic("p3_49972_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("至高无上第二次（Raidwide/High）：开启坚角清汁覆盖高伤全屏AOE")
            .UseCommand("mit.party.kerachole");
    }

    private static void InvokeKrasisIfReady(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (FrameQuery.ActionReadyForExplicitTarget(in frame, KrasisKey))
            ctx.InvokeCommand("mit.ally.krasis");
    }
}
