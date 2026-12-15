using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Top.Pictomancer;

public sealed class P07_P6Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.AllowBurstWindow("p6", 40381, 60381);
        plan.AllowBurstWindow("p6", 160381, 178147);
        plan.AllowBurstWindow("p6", 218287, 226287);
        plan.HoldBurstWindow("p6", 241126, 245884);

        plan.OnMechanic("p6_32788_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 西格玛 代码：＊能＊（全团致命AOE，交坦培拉扩散团盾）")
            .UseCommand("mit.party.tempera_grassa");

        plan.OnMechanic("p6_32789_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 欧米茄 代码：＊能＊（全团致命魔法AOE，交昏乱）")
            .UseCommand("mit.party.addle")
            .Confirm("addle", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p6_32626_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 盲信（转场不可选中高伤AOE，交坦培拉扩散团盾）")
            .UseCommand("mit.party.tempera_grassa");
    }
}
