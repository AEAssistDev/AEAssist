using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex74.Bard;

/// <summary>
/// 格莱杨拉波尔歼殛战 P4（脱轨攻势）：续接 4 分钟爆发后半段。
/// </summary>
public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 0, 10088);
    }
}
