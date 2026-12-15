using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Bard;

/// <summary>
/// 恩欧歼殛战 P4（追尾波动 终盘）：开启 8 分钟爆发冲刺斩杀。
/// </summary>
public sealed class P04_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 50030, 70030);
    }
}
