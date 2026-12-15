using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.WhiteMage;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);

        plan.OnMechanic("p1_48639_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/物理·高伤) · 神祝祷预铺单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p1_46518_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("炽焰冲击 (死刑/物理·致命) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p1_46525_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("浪顶炽火 (死刑/魔法·高伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p1_46529_1", TimelineAnchor.Impact, leadMs: 4000, windowMs: 2000)
            .Note("空中旋火 (多段AOE/魔法·中伤) · 节制 10% 团减+20% 增疗覆盖多段")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p1_46538_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("火浪回切 (全场AOE/魔法·高伤) · 若礼仪之铃就绪则离体群抬兜底")
            .Run(TryCastLiturgy);
        plan.OnMechanic("p1_48639_6", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/物理·低伤) · 神祝祷补单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p1_48639_7", TimelineAnchor.Impact, leadMs: 4000, windowMs: 2000)
            .Note("攻击 (死刑/物理·中伤) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p1_46520_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("斗志昂扬 (全场AOE/魔法·中伤) · 全大赦 10% 减伤并联动群疗")
            .UseCommand("mit.party.plenary");
    }

    private static void TryCastLiturgy(in CombatFrame frame, ITimelineJobContext ctx)
    {
        ctx.InvokeCommand("mit.party.liturgy");
    }
}
