using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M11S.WhiteMage;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.AllowBurstWindow("p3", 19312, 34312);
        plan.AllowBurstWindow("p3", 139312, 154312);
        plan.AllowBurstWindow("p3", 259312, 274312);
        plan.AllowBurstWindow("p3", 379312, 394312);

        plan.OnMechanic("p3_46122_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("举世无双的霸王 (全场AOE/物理·致命) · 节制 10% 团减+20% 增疗保命")
            .UseCommand("mit.party.temperance")
            .Confirm("temperance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_46124_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("火焰流 (死刑/魔法·致命) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p3_46085_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/物理·高伤) · 神祝祷预铺单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_46138_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("大火 #1 (全场AOE/魔法·高伤) · 全大赦 10% 减伤并联动群疗")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p3_46138_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("大火 #2 (全场AOE/魔法·致命) · 若礼仪之铃就绪则离体群抬覆盖后续连炸")
            .Run(TryCastLiturgy);
        plan.OnMechanic("p3_46134_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("夺命链 #1 (死刑/魔法·致命) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p3_46134_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("夺命链 #2 (死刑/魔法·致命) · 神祝祷预铺单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_47760_1", TimelineAnchor.Impact, leadMs: 4000, windowMs: 2000)
            .Note("绝命分断击 (全场AOE/物理·致命) · 提前交节制为后续天顶的主宰对齐 120s CD")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p3_46085_6", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/物理·低伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_46085_9", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/物理·低伤) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p3_46085_10", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/物理·低伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_46085_12", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/物理·低伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_46153_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("重陨石 (多段AOE/魔法·致命) · 全大赦 10% 减伤并联动群疗")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p3_46085_14", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/物理·低伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_46086_1", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("天顶的主宰 #1 (全场AOE/物理·致命) · 卡CD节制 10% 团减保命")
            .UseCommand("mit.party.temperance");
        plan.OnMechanic("p3_46124_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("火焰流 (死刑/魔法·致命) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p3_46085_17", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/物理·低伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_46086_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("天顶的主宰 #2 (全场AOE/物理·致命) · 若礼仪之铃就绪则离体群抬保命")
            .Run(TryCastLiturgy);
        plan.OnMechanic("p3_46164_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("融解轰击 (死刑/魔法·中伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p3_46166_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("轰击 (死刑/魔法·致命) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p3_46086_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("天顶的主宰 #3 (全场AOE/物理·致命) · 全大赦 10% 减伤并联动群疗")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p3_46174_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("碎心踢 (死刑/魔法·高伤) · 神祝祷单体护盾收尾")
            .UseCommand("mit.ally.benison");
    }

    private static void TryCastLiturgy(in CombatFrame frame, ITimelineJobContext ctx)
    {
        ctx.InvokeCommand("mit.party.liturgy");
    }
}
