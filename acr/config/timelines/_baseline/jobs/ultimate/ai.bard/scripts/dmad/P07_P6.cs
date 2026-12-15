using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Bard;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 10_607, 17_636);
        plan.AllowBurstWindow("p6", 130_607, 150_607);
        plan.AllowBurstWindow("p6", 250_607, 268_472);

        plan.OnMechanic("p6_47937_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 终局开场连续多段伤害（47937 高伤交大地神增疗）")
            .UseCommand("mit.party.natures_minne")
            .Confirm("natures-minne", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6_47925_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 终局大AOE（47925 致命伤害交行吟）")
            .UseCommand("mit.party.troubadour")
            .Confirm("troubadour", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6_47929_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 终局连发致命AOE前段（47929 交大地神增疗）")
            .UseCommand("mit.party.natures_minne")
            .Confirm("natures-minne", timeoutMs: 4000, phaseBound: true);
    }
}
