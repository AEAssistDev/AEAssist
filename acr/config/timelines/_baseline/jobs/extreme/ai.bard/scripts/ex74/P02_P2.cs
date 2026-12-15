using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Bard;

/// <summary>
/// 格莱杨拉波尔歼殛战 P2（炮塔交叉）：短转场输出阶段，保留 2 分钟爆发与团减至 P3。
/// </summary>
public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");
    }
}
