using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Warrior;

public sealed class P03_P3Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3");

        plan.OnMechanic("p3_18529_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P3 重罚神判（时间停止后高伤死刑开战栗抬血线）")
            .UseCommand("mit.self.thrill");
        plan.OnMechanic("p3_19072_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 神罚射线（多段致命死刑开原初的勇猛）")
            .UseCommand("mit.self.bloodwhetting")
            .Confirm("raw-intuition", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p3_19072_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P3 神罚射线（多段致命死刑开死斗硬吃）")
            .UseCommand("mit.self.holmgang");
        plan.OnMechanic("p3_18812_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P3 攻击（死刑后平A段开复仇）")
            .UseCommand("mit.self.vengeance")
            .Confirm("vengeance", timeoutMs: 4000, phaseBound: true);
    }
}
