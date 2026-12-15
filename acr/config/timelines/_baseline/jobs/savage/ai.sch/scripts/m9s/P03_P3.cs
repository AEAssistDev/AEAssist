using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.Scholar;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 97091, 112091);

        plan.OnMechanic("p3_45933_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("全场杀伤 (全场AOE/高伤魔法) - 召唤炽天准备慰藉双群盾")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p3_45935_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命的闭幕曲 (全场AOE/致命魔法) - 预铺野战治疗阵")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p3_45970_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("以太流失 (死刑/高伤魔法) - 生命回生法 (+10%HP上限与受疗)")
            .UseCommand("mit.ally.protraction")
            .Confirm("protraction", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_45970_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("以太流失 (多段AOE/高伤魔法) - 异想的幻光 (-5%魔法减伤/+10%治疗)")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p3_45951_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("硬核之声 (死刑2连/致命魔法) - 豆子就绪时挂深谋远虑之策")
            .Run(TryExcogitationIfAetherflow);
        plan.OnMechanic("p3_45942_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("共振波 (多段AOE/魔法) - 预铺野战治疗阵")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p3_45938_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("贪欲无厌 (全场AOE/高伤魔法) - 预铺野战治疗阵")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p3_45926_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("施虐的尖啸 (全场AOE/高伤魔法) - 疾风怒涛 (-10%减伤20s+移速)")
            .UseCommand("mit.party.expedient")
            .Confirm("expedient", timeoutMs: 4000, phaseBound: true);
    }

    private static void TryExcogitationIfAetherflow(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.JobGauge?.Scholar is { Aetherflow: > 0 })
        {
            ctx.InvokeCommand("mit.ally.excogitation");
        }
    }
}
