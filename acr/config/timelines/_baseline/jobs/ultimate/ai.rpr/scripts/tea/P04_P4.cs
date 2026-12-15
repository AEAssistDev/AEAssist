using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Reaper;

public sealed class P04_P4Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey FeintKey = new("feint");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.HoldBurstWindow("p4", 8_833, 68_430);
        plan.AllowBurstWindow("p4", 68_430, 88_430);

        plan.OnMechanic("p4", "p4_18812_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 攻击 #3（时空潜行落地物理死刑交牵制）")
            .Poll(PollFeint);

        plan.OnMechanic("p4", "p4_19074_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 圣炎（致命死刑分摊开神秘纹）")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4", "p4_18517_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 激光战轮（次元断绝击退前开亲疏自行）")
            .UseCommand("util.anti_kb");

        plan.OnMechanic("p4", "p4_19075_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 百万神圣 #1（落地致命全屏AOE交神秘纹）")
            .UseCommand("mit.self.arcane_crest")
            .Confirm("arcane-crest", timeoutMs: 4000, phaseBound: true);
    }

    private static bool PollFeint(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (!FrameQuery.HasAttackableTarget(in frame))
            return false;

        if (FrameQuery.Action(in frame, FeintKey) is not
            {
                Availability: Availability.Available,
                IsUnlocked: true,
                ResolvedId: > 0,
                IsOffCooldown: true
            } state
            || (state.IsUsable != true && state.IsResourceSufficient == false))
        {
            return false;
        }

        ctx.InvokeCommand("mit.party.feint");
        return true;
    }
}
