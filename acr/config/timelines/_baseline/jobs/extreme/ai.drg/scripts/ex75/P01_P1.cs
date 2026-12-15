using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Dragoon;

public sealed class P01_P1Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        // P1 全部死刑与全屏 AOE 均为魔法伤害且无击退；按 60s/120s 爆发轴对齐可输出窗口（155.5s 起不可选中）。
        plan.AllowBurstWindow("p1", 5000, 25000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.AllowBurstWindow("p1", 125000, 145000);
    }
}
