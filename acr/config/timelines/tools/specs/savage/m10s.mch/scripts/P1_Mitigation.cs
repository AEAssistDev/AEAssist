using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.Machinist;

public sealed class P1_MitigationScript : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.OnMechanic("p1", 46520, occurrence: 1, TimelineAnchor.Impact, leadMs: 6_000, windowMs: 1_500)
            .Note("P1 斗志昂扬前 6s 开启策动并等待服务器确认")
            .UseCommand("mit.party.tactician")
            .Confirm("tactician", timeoutMs: 4_000, phaseBound: true);
    }
}
