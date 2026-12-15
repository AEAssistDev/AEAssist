using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Uwu.Bard;

public sealed class P1_GarudaScript : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1", "wind-end");

        plan.AllowBurstWindow("p1", 5_000, 25_000);
        plan.HoldBurstWindow("p1", 125_000, 132_344);

        plan.OnMechanic("p1", "p1_11074_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 寒风之歌（起手AOE交行吟）")
            .UseCommand("mit.party.troubadour")
            .Confirm("troubadour", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1", "p1_11093_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 大气爆发（觉醒大AOE交大地神增疗）")
            .UseCommand("mit.party.natures_minne")
            .Confirm("natures-minne", timeoutMs: 4000, phaseBound: true);
    }
}
