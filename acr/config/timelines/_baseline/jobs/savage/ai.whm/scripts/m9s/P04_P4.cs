using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.WhiteMage;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 74607, 89607);
        plan.AllowBurstWindow("p4", 194607, 209607);

        plan.OnMechanic("p4_45963_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("掉落 (死刑/物理·中伤) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p4_45956_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("魅亡之音 (全场AOE/魔法·高伤) · 全大赦 10% 减伤并联动群疗")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p4_45963_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("掉落 (死刑/物理·中伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_47048_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/魔法·低伤) · 神祝祷补单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_45933_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("全场杀伤 (全场AOE/魔法·高伤) · 全大赦 10% 减伤并联动群疗")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p4_45936_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("致命的闭幕曲 (全场AOE/魔法·致命) · 节制 10% 团减+20% 增疗保命")
            .UseCommand("mit.party.temperance")
            .Confirm("temperance", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47048_6", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/魔法·低伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_47235_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("音速流散 (死刑/魔法·致命) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p4_45983_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("音速集聚 (全场AOE/魔法·高伤) · 全大赦 10% 减伤并联动群疗")
            .UseCommand("mit.party.plenary");
        plan.OnMechanic("p4_47235_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("音速流散 (死刑/魔法·致命) · 神祝祷预铺单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_45985_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("血锁牢狱 (全场AOE/魔法·高伤) · 若礼仪之铃就绪则离体群抬兜底")
            .Run(TryCastLiturgy);
        plan.OnMechanic("p4_47048_9", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("攻击 (死刑/魔法·低伤) · 神祝祷单体护盾")
            .UseCommand("mit.ally.benison");
        plan.OnMechanic("p4_45987_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("爆炸 (死刑/魔法·高伤) · 水流幕 15% 单体减伤")
            .UseCommand("mit.ally.aquaveil");
        plan.OnMechanic("p4_45955_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("粗暴之雨 (全场AOE/魔法·中伤) · 全大赦 10% 减伤收尾")
            .UseCommand("mit.party.plenary");
    }

    private static void TryCastLiturgy(in CombatFrame frame, ITimelineJobContext ctx)
    {
        ctx.InvokeCommand("mit.party.liturgy");
    }
}
