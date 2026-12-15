using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.WhiteMage;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 0, 8125);
        plan.AllowBurstWindow("p3", 113125, 128125);

        plan.OnMechanic("p3_49937_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("后半开场死刑：神祝祷单保")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p3_49972_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("至高无上高伤全屏：全大赦减伤接群抬")
            .UseCommand("mit.party.plenary")
            .Confirm("plenary-indulgence", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_49937_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("回归波动后死刑：神赐之息预铺护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_50046_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("暗影神圣二连高伤全屏：节制全队减伤与增疗")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p3_49937_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("暗影神圣后死刑：神赐之息单保")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_49984_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("回归重波动致命全屏：全大赦减伤接群抬")
            .UseCommand("mit.party.plenary")
            .Confirm("plenary-indulgence", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_49937_6", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("零次元后死刑：神祝祷单保")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p3_50007_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("强爆炸死刑：神赐之息预铺护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_49972_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("至高无上高伤全屏：全大赦减伤接群抬")
            .UseCommand("mit.party.plenary")
            .Confirm("plenary-indulgence", timeoutMs: 4000, phaseBound: true);
    }
}
