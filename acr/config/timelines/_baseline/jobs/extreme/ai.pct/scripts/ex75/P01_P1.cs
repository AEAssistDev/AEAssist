using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Pictomancer;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 25000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.AllowBurstWindow("p1", 125000, 145000);

        plan.OnMechanic("p1_49984_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("回归重波动 (魔法全屏/致死)：昏乱降低魔法伤害")
            .UseCommand("mit.party.addle")
            .Confirm("addle", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50042_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("核心熔毁 (魔法多段/高伤)：坦培拉草绘全队减伤")
            .UseCommand("mit.party.tempera_grassa");
        plan.OnMechanic("p1_50044_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("深度冻结 (魔法全屏/致死)：昏乱降低魔法伤害（覆盖后续流星雨）")
            .UseCommand("mit.party.addle")
            .Confirm("addle", timeoutMs: 4000, phaseBound: true);
    }
}
