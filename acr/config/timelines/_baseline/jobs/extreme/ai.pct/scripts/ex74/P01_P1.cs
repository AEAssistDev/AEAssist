using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Pictomancer;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 25000);
        plan.AllowBurstWindow("p1", 65000, 67148);

        plan.OnMechanic("p1_45670_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("超增压急行 (击退/中)：沉稳咏唱防击退")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p1_45680_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("无控急行 (物理全屏/致死)：坦培拉草绘全队减伤")
            .UseCommand("mit.party.tempera_grassa");
    }
}
