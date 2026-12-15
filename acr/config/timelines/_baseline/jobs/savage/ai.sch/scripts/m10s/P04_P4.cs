using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.Scholar;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 22397, 37397);
        plan.AllowBurstWindow("p4", 142397, 157397);

        plan.OnMechanic("p4_44487_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("混合爆破 (全场AOE/中等魔法) - 预铺野战治疗阵")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4_46546_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限浪波 (单体魔法) - 生命回生法 (+10%HP上限与受疗)")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p4_44487_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("混合爆破 (全场AOE/中等魔法) - 异想的幻光 (-5%魔法减伤/+10%治疗)")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p4_46546_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限浪波 (单体中等魔法) - 豆子就绪时挂深谋远虑之策")
            .Run(TryExcogitationIfAetherflow);
        plan.OnMechanic("p4_44487_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("混合爆破 (全场AOE/中等魔法) - 预铺野战治疗阵")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4_46520_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("斗志昂扬 (全场AOE/中等魔法) - 炽天附体 (20s全队HoT+瞬发盾)")
            .UseCommand("mit.party.seraphism");
        plan.OnMechanic("p4_48639_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("终盘平A (单体物理) - 生命回生法补单保")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p4_46529_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("空中旋火 (多段AOE/魔法) - 预铺野战治疗阵")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4_48640_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("终盘平A (单体物理) - 豆子就绪时挂深谋远虑之策")
            .Run(TryExcogitationIfAetherflow);
        plan.OnMechanic("p4_46521_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("斗志昂扬 (全场AOE/中等魔法) - 疾风怒涛 (-10%减伤20s+移速)")
            .UseCommand("mit.party.expedient");
        plan.OnMechanic("p4_46510_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限火蛇夺浪 (全场AOE/致命魔法) - 召唤炽天准备慰藉双群盾")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p4_46511_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限水蛇夺浪 (全场AOE/高伤魔法) - 叠加野战治疗阵 (-10%减伤+HoT)")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p4_46585_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("立式火浪 (死刑/高伤魔法) - 生命回生法 (+10%HP上限与受疗)")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p4_46586_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("立式水浪 (死刑/致命魔法) - 豆子就绪时挂深谋远虑之策")
            .Run(TryExcogitationIfAetherflow);
        plan.OnMechanic("p4_46581_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("炽红返场 (全场AOE/中等魔法) - 预铺野战治疗阵")
            .UseCommand("mit.party.sacred_soil");
    }

    private static void TryExcogitationIfAetherflow(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.JobGauge?.Scholar is { Aetherflow: > 0 })
        {
            ctx.InvokeCommand("mit.ally.excogitation");
        }
    }
}
