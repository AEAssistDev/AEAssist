using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Samurai;

public sealed class P04_P4Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey FeintKey = new("feint");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.HoldBurstWindow("p4", 8_833, 68_430);
        plan.AllowBurstWindow("p4", 68_430, 83_430);

        plan.OnMechanic("p4_18539_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 阿尔法之剑（二麻收尾上天高伤多段交天眼通）")
            .UseCommand("mit.self.tengentsu");

        plan.OnMechanic("p4_18812_1", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2500)
            .Note("P4 落地物理平A（高伤物理死刑交牵制）")
            .Poll(PollFeintIfTargetable);

        plan.OnMechanic("p4_19074_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 圣炎（致命魔法分摊交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_18517_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 激光战轮（断绝击退前开亲疏自行）")
            .UseCommand("util.anti_kb");

        plan.OnMechanic("p4_19025_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 净化射线（断绝高伤分摊交天眼通）")
            .UseCommand("mit.self.tengentsu");

        plan.OnMechanic("p4_19075_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 百万神圣2（落地连续致命AOE交天眼通）")
            .UseCommand("mit.self.tengentsu")
            .Confirm("third-eye", timeoutMs: 4000, phaseBound: true);
    }

    private static bool PollFeintIfTargetable(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (FrameQuery.Action(frame, FeintKey) is not { Availability: Availability.Available, IsUnlocked: true, IsOffCooldown: true }
            || !FrameQuery.TryCurrentEntity(frame, out var target)
            || TargetSelection.Admit(frame, target.ObjectId) != TargetAdmission.Admitted
            || target.IsHostile != true
            || (FrameQuery.HitboxDistanceYalms(frame.Player, target) is { } distance && distance > 10f))
        {
            return false;
        }

        ctx.InvokeCommand("mit.party.feint");
        return true;
    }
}
