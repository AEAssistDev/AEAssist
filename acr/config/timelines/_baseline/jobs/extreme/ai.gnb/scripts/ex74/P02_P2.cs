using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Gunbreaker;

/// <summary>
/// 格莱杨拉波尔歼殛战 P2（炮塔交叉）绝枪战士脚本。
/// </summary>
public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 0, 5852);
    }
}
