using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Dancer;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.HoldBurstWindow("p3", 31699, 44024);
        plan.AllowBurstWindow("p3", 44024, 64024);
        plan.AllowBurstWindow("p3", 70830, 78830);
        plan.AllowBurstWindow("p3", 130830, 138492);

        plan.OnMechanic("p3_11152_1", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("P3 大地之怒（转场致命AOE交治疗之华尔兹抬血）")
            .UseCommand("mit.party.curing_waltz");
        plan.OnMechanic("p3_11110_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 大地粉碎（石牢后跳砸全屏交防守之桑巴）")
            .UseCommand("mit.party.shield_samba");
        plan.OnMechanic("p3_11288_2", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("P3 尾段11连怒震（多人掉血时交治疗之华尔兹抬血）")
            .Run(MitigateLateTumultIfInjured);
    }

    private static void MitigateLateTumultIfInjured(in CombatFrame frame, ITimelineJobContext ctx)
    {
        var injured = frame.CountInjuredParty(0.80, out var hpSpread);
        if (injured >= 2 || hpSpread >= 0.25)
        {
            ctx.InvokeCommand("mit.party.curing_waltz");
            ctx.LogInfo("P3 尾段怒震检测到多人掉血，开启治疗之华尔兹");
        }
    }
}
