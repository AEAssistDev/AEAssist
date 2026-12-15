using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.Astrologian;

public sealed class P02_P2Script : ITimelineJobScript
{
    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 92305, 112305);

        plan.OnMechanic("p2_18882_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 龙卷风（P2开场全屏AOE交命运之轮）")
            .UseCommand("mit.party.collective_unconscious")
            .Confirm("collective-unconscious", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_18487_1", TimelineAnchor.Impact, leadMs: 5000, windowMs: 2000)
            .Note("P2 光子炮（双体分摊连击交中间学派）")
            .UseCommand("mit.party.neutral_sect")
            .Confirm("neutral-sect", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_18497_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 冲击雷（第一次死刑交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_18514_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 地雷爆炸（接雷死刑交擢升）")
            .Run(TryExaltation);

        plan.OnMechanic("p2_18497_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 冲击雷（第二次死刑交天星交错第二层）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_18496_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 冲击波（第二次水波AOE交命运之轮）")
            .Run(TryCollectiveUnconscious);

        plan.OnMechanic("p2_18882_2", TimelineAnchor.Impact, leadMs: 4000, windowMs: 3000)
            .Note("P2 龙卷风（传毒前全屏AOE交大宇宙）")
            .Poll(TryMacrocosmos);

        plan.OnMechanic("p2_18497_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 冲击雷（第三次死刑交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_18487_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P2 光子炮（单目标高伤死刑交天星交错）")
            .UseCommand("mit.ally.celestial_intersection")
            .Confirm("celestial-intersection", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_18503_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P2 双重火箭飞拳（双T合击死刑交擢升）")
            .Run(TryExaltation);
    }

    private static readonly ActionCatalogKey MacrocosmosKey = new("macrocosmos");
    private static readonly ActionCatalogKey ExaltationKey = new("exaltation");
    private static readonly ActionCatalogKey CollectiveUnconsciousKey = new("collective-unconscious");
    private const uint MacrocosmosStatusId = 2718u;

    private static bool TryMacrocosmos(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.AoeDisabled
            || FrameQuery.HasOwnedStatus(in frame, MacrocosmosStatusId)
            || !FrameQuery.ActionReadyForExplicitTarget(in frame, MacrocosmosKey))
        {
            return false;
        }

        ctx.InvokeCommand("mit.party.macrocosmos");
        return true;
    }

    private static void TryExaltation(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (FrameQuery.ActionReadyForExplicitTarget(in frame, ExaltationKey))
            ctx.InvokeCommand("mit.ally.exaltation");
    }

    private static void TryCollectiveUnconscious(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (FrameQuery.ActionReadyForExplicitTarget(in frame, CollectiveUnconsciousKey))
            ctx.InvokeCommand("mit.party.collective_unconscious");
    }
}
