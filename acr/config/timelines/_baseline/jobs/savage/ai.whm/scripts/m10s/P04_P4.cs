using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.WhiteMage;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 22397, 37397);
        plan.AllowBurstWindow("p4", 142397, 157397);

        plan.OnMechanic("p4_44487_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("混合爆破 (全场AOE/魔法·中伤) · 全大赦 10% 减伤并联动群疗")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p4_46546_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("极限浪波 (死刑/魔法·低伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_46546_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("极限浪波 (死刑/魔法·中伤) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p4_48639_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/物理·低伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_46529_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("空中旋火 (多段AOE/魔法·中伤) · 若礼仪之铃就绪则离体群抬兜底")
            .Run(TryCastLiturgy);
        plan.OnMechanic("p4_48639_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/物理·低伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_46521_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("斗志昂扬 (全场AOE/魔法·中伤) · 全大赦 10% 减伤并联动群疗")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p4_46510_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("极限火蛇夺浪/极限水蛇夺浪 (双Boss全场AOE/魔法·致命) · 节制 10% 团减+20% 增疗保命")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p4_46585_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("立式火浪 (死刑/魔法·高伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_46586_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("立式水浪 (死刑/魔法·致命) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p4_46577_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("火浪急转 (死刑/魔法·中伤) · 神祝祷单体护盾收尾")
            .UseCommand("mit.ally.benison");
    }

    private static void TryCastLiturgy(in CombatFrame frame, ITimelineJobContext ctx)
    {
        ctx.InvokeCommand("mit.party.liturgy");
    }
}
