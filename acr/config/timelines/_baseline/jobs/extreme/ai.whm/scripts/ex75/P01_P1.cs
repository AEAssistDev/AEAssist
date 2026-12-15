using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.WhiteMage;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 125000, 140000);

        plan.OnMechanic("p1_49937_1", TimelineAnchor.Impact, leadMs: 760, windowMs: 2000)
            .Note("开场四连高伤死刑：神祝祷单保坦克")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p1_49937_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("换坦高伤死刑：神赐之息预铺护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p1_49984_1", TimelineAnchor.Impact, leadMs: 5500, windowMs: 2000)
            .Note("回归重波动致命全屏：提前放置礼仪之铃")
            .UseCommand("mit.party.liturgy")
            .Confirm("liturgy-of-the-bell", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50042_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("核心熔毁八连高伤：全大赦减伤接群抬")
            .UseCommand("mit.party.plenary")
            .Confirm("plenary-indulgence", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50007_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("强爆炸第一轮死刑：神祝祷单保")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p1_50007_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("强爆炸第二轮死刑：神赐之息预铺护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p1_50044_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("深度冻结致命全屏：节制长窗口覆盖全屏连招")
            .UseCommand("mit.party.temperance")
            .Confirm("temperance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49937_7", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("双全屏间死刑：神赐之息单保")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p1_50049_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("流星雨致命全屏：全大赦减伤接群抬")
            .UseCommand("mit.party.plenary")
            .Confirm("plenary-indulgence", timeoutMs: 4000, phaseBound: true);
    }
}
