using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.Monk;

public sealed class P05_P4Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 73898, 93898);
        plan.AllowBurstWindow("p4", 133898, 141898);
        plan.AllowBurstWindow("p4", 193898, 213898);
        plan.AllowBurstWindow("p4", 253898, 261898);

        plan.OnMechanic("p4_47864_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 卡奥斯与艾克斯迪斯致命连击（交真言增疗）")
            .UseCommand("mit.party.mantra")
            .Confirm("mantra", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47884_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 双体致命死刑 #3（开金刚极意自保）")
            .UseCommand("mit.self.riddle_of_earth");

        plan.OnMechanic("p4_47868_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 中段致命连击（交真言增疗）")
            .UseCommand("mit.party.mantra")
            .Confirm("mantra", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47856_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 尾段致命死刑（开金刚极意自保）")
            .UseCommand("mit.self.riddle_of_earth");

        plan.OnMechanic("p4_49744_20", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 攻击 #20（尾段高伤物理死刑交牵制）")
            .UseCommand("mit.party.feint")
            .Confirm("feint", timeoutMs: 4000, phaseBound: true);
    }
}
