using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Bard;

public sealed class P3_TitanScript : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3", "earth-end");

        plan.AllowBurstWindow("p3", 44_500, 64_500);

        plan.OnMechanic("p3", "p3_11111_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 大怒震（石牢后全屏AOE交行吟）")
            .UseCommand("mit.party.troubadour")
            .Confirm("troubadour", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p3", "p3_11288_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 尾段11连怒震（全队半血以下时交大地神抬血）")
            .Run(MitigateLateTumultIfInjured);
    }

    private static void MitigateLateTumultIfInjured(in CombatFrame frame, ITimelineJobContext ctx)
    {
        var injured = frame.CountInjuredParty(0.80, out var hpSpread);
        if (injured >= 2 || hpSpread >= 0.25)
        {
            ctx.InvokeCommand("mit.party.natures_minne");
            ctx.LogInfo("P3 尾段怒震检测到多人掉血，开启大地神的抒情恋歌");
        }
    }
}
