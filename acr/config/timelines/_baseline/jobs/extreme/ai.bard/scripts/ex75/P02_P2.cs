using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Bard;

/// <summary>
/// 恩欧歼殛战 P2（虚无转场与暗影）：避开开场不可选中窗口，于阶段末开启 4 分钟爆发前半段。
/// </summary>
public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 75395, 82270);
    }
}
