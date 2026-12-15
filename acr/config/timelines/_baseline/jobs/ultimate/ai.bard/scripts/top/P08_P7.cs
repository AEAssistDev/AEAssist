using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Bard;

public sealed class P08_P7Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p7");

        plan.HoldBurstWindow("p7", 0, 58_324);
        plan.AllowBurstWindow("p7", 58_324, 78_324);
        plan.AllowBurstWindow("p7", 178_324, 198_324);
        plan.AllowBurstWindow("p7", 298_324, 318_324);

        plan.OnMechanic("p7_31649_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 宇宙记忆（最终阶段开场致命AOE交行吟）")
            .UseCommand("mit.party.troubadour")
            .Confirm("troubadour", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p7_31656_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 宇宙龙炎 #1（第一轮分摊致命AOE交大地神增疗）")
            .UseCommand("mit.party.natures_minne")
            .Confirm("natures-minne", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p7_31658_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 波动炮 #2（第二轮致命AOE交行吟）")
            .UseCommand("mit.party.troubadour")
            .Confirm("troubadour", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p7_31670_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 魔数 #1（狂暴前连发致命AOE交大地神增疗）")
            .UseCommand("mit.party.natures_minne")
            .Confirm("natures-minne", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p7_31670_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 魔数 #2（狂暴前连发致命AOE交行吟）")
            .UseCommand("mit.party.troubadour")
            .Confirm("troubadour", timeoutMs: 4000, phaseBound: true);
    }
}
