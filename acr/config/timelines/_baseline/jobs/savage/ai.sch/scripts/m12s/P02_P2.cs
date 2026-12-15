using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M12S.Scholar;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 34849, 49849);
        plan.AllowBurstWindow("p2", 154849, 169849);

        plan.OnMechanic("p2_46251_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("分裂灾变 (死刑/致命魔法) - 豆子就绪时挂深谋远虑之策")
            .Run(TryExcogitationIfAetherflow);
        plan.OnMechanic("p2_46295_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("补天之手 (全场AOE/致命魔法) - 预铺野战治疗阵")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p2_46237_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极饿伸展 (全场AOE/致命魔法) - 召唤炽天准备慰藉双群盾")
            .UseCommand("mit.party.seraph");
        plan.OnMechanic("p2_47558_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("溅血 (全场AOE/高伤魔法) - 预铺野战治疗阵")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p2_46230_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命灾变第1击 (死刑/高伤魔法) - 生命回生法覆盖连击")
            .UseCommand("mit.ally.protraction");
        plan.OnMechanic("p2_46232_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命灾变终结击 (死刑/致命魔法) - 豆子就绪时挂深谋远虑之策")
            .Run(TryExcogitationIfAetherflow);
        plan.OnMechanic("p2_44489_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("喋血第1波 (全场AOE/致命魔法) - 预铺野战治疗阵")
            .UseCommand("mit.party.sacred_soil");
        plan.OnMechanic("p2_46293_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("细胞轰炸 (全场AOE/高伤魔法) - 疾风怒涛 (-10%减伤20s+移速)")
            .UseCommand("mit.party.expedient");
        plan.OnMechanic("p2_44489_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("喋血第2波 (全场AOE/致命魔法) - 异想的幻光 (-5%魔法减伤/+10%治疗)")
            .UseCommand("mit.party.fey_illumination");
        plan.OnMechanic("p2_46292_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("细胞爆炸/轰炸 (多段高伤AOE) - 炽天附体 (20s全队HoT+瞬发盾)")
            .UseCommand("mit.party.seraphism");
        plan.OnMechanic("p2_47559_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("追猎重击 (击退/物理) - 沉稳咏唱防击退保读条")
            .UseCommand("util.anti_kb")
            .Confirm("surecast", timeoutMs: 4000, phaseBound: true);
    }

    private static void TryExcogitationIfAetherflow(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.JobGauge?.Scholar is { Aetherflow: > 0 })
        {
            ctx.InvokeCommand("mit.ally.excogitation");
        }
    }
}
