using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M12S.Dragoon;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        // 00:05..03:13 开场及前3分钟爆发窗口（P1全为魔法伤害，不排物理牵制）
        plan.AllowBurstWindow("p1", 5000, 25000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.AllowBurstWindow("p1", 125000, 145000);
        plan.AllowBurstWindow("p1", 185000, 193000);
    }
}
