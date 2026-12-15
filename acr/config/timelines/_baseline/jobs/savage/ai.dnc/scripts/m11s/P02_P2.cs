using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M11S.Dancer;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 48497, 68497);
        plan.AllowBurstWindow("p2", 108497, 116497);

        plan.OnMechanic("p2_46086_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("天顶的主宰 · 物理全屏致命 → 守卫之桑巴")
            .UseCommand("mit.party.shield_samba")
            .Confirm("shield-samba", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46116_1", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("霸王飓风 · 魔法多段高伤 → 治疗之华尔兹")
            .UseCommand("mit.party.curing_waltz")
            .Confirm("curing-waltz", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_46107_3", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("重打击 · 物理全屏高伤 → 治疗之华尔兹")
            .UseCommand("mit.party.curing_waltz")
            .Confirm("curing-waltz", timeoutMs: 4000, phaseBound: true);
    }
}
