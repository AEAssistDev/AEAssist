using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M9S.Bard;

public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 74_607, 94_607);
        plan.AllowBurstWindow("p4", 194_607, 214_607);

        plan.OnMechanic("p4", "p4_45956_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 魅亡之音（第二轮全屏AOE交大地神增疗）")
            .UseCommand("mit.party.natures_minne")
            .Confirm("natures-minne", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4", "p4_45936_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 致命的闭幕曲（高危全屏AOE交行吟）")
            .UseCommand("mit.party.troubadour")
            .Confirm("troubadour", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4", "p4_45985_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 血锁牢狱（高伤全屏AOE交大地神增疗）")
            .UseCommand("mit.party.natures_minne")
            .Confirm("natures-minne", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4", "p4_45955_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 粗暴之雨（终盘全屏AOE交行吟）")
            .UseCommand("mit.party.troubadour")
            .Confirm("troubadour", timeoutMs: 4000, phaseBound: true);
    }
}
