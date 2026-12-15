using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.Bard;

public sealed class P3_P4_WaterPrisonScript : ITimelineJobScript
{
    private const uint ArmysPaeonStatusId = 2218;
    private const uint WaterPrisonDataId = 19292;

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3", "p4");

        plan.DeclareFlag("delayPrison", true);
        plan.DeclareFlag("burstObserved", false);
        plan.DeclareFlag("prisonHoldArmed", false);

        plan.OnMechanic("p3", 46570, occurrence: 1, TimelineAnchor.Start, leadMs: 17_000, windowMs: 25_000)
            .Note("P3 水牢前等待诗人军神歌状态")
            .Poll(WaitForJobBurstStatus);

        plan.OnMechanic("p3", 46570, occurrence: 1, TimelineAnchor.Start, leadMs: 2_000, windowMs: 10_000)
            .Note("P3 水牢出现且已开军神歌时暂缓爆发 56s")
            .Poll(HoldBurstWhenPrisonVisible);

        plan.OnMechanic("p4", 44487, occurrence: 6, TimelineAnchor.Start, leadMs: 1_500, windowMs: 10_000)
            .Note("P4 第6次混合爆破前释放爆发")
            .Poll(ReleaseBurstAtP4Split);
    }

    private static bool WaitForJobBurstStatus(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (!ctx.GetFlag("delayPrison"))
            return true;

        if (frame.HasPlayerStatus(ArmysPaeonStatusId))
        {
            ctx.SetFlag("burstObserved", true);
            return true;
        }

        return false;
    }

    private static bool HoldBurstWhenPrisonVisible(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (!ctx.GetFlag("delayPrison"))
            return true;

        if (ctx.GetFlag("burstObserved") && frame.HasTargetableEnemy(WaterPrisonDataId))
        {
            ctx.HoldBurst(maxDurationMs: 56_000, phaseBound: false);
            ctx.SetFlag("prisonHoldArmed", true);
            return true;
        }

        return false;
    }

    private static bool ReleaseBurstAtP4Split(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (ctx.GetFlag("prisonHoldArmed"))
            ctx.ReleaseBurst();

        return true;
    }
}
