using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M12S.WhiteMage;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 34849, 49849);
        plan.AllowBurstWindow("p2", 154849, 169849);

        plan.OnMechanic("p2_46251_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("分裂灾变 (死刑/魔法·致命) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p2_46295_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("补天之手 (全场AOE/魔法·致命) · 节制 10% 团减+20% 增疗保命")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p2_46237_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("极饿伸展 (全场AOE/魔法·致命) · 全大赦 10% 减伤并联动群疗")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p2_46230_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("致命灾变 #1 (死刑/魔法·高伤) · 神祝祷预铺 15s 单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p2_46232_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("致命灾变 #2 (死刑/魔法·致命) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p2_44489_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("喋血 #1 (全场AOE/魔法·致命) · 若礼仪之铃就绪则离体群抬保命")
            .Run(TryCastLiturgy);
        plan.OnMechanic("p2_44489_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("喋血 #2 (全场AOE/魔法·致命) · 节制 10% 团减覆盖后续细胞轰炸")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p2_47559_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("追猎重击 (击退/物理·中伤) · 沉稳咏唱 6s 防击退")
            .UseCommand("util.anti_kb");
    }

    private static void TryCastLiturgy(in CombatFrame frame, ITimelineJobContext ctx)
    {
        ctx.InvokeCommand("mit.party.liturgy");
    }
}
