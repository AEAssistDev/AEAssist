using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.M10S.Machinist;

public sealed class P3_P4_WaterPrisonScript : ITimelineJobScript
{
    private const uint HyperchargedStatusId = 3864;
    private const uint WaterPrisonDataId = 19292;

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p3", "p4");

        plan.DeclareFlag("delayPrison", true);
        plan.DeclareFlag("burstObserved", false);
        plan.DeclareFlag("prisonHoldArmed", false);
        plan.DeclareInt("prisonHoldStartMs", 0);

        plan.OnMechanic("p3", 46570, occurrence: 1, TimelineAnchor.Start, leadMs: 7_000, windowMs: 15_000)
            .Note("P3 水牢前等待机工 Hypercharged 状态")
            .Poll(WaitForJobBurstStatus);

        plan.OnMechanic("p3", 46570, occurrence: 1, TimelineAnchor.Start, leadMs: 2_000, windowMs: 10_000)
            .Note("P3 水牢出现且 Hypercharged 激活时暂缓爆发 56s")
            .Poll(HoldBurstWhenPrisonVisible);

        plan.OnPhaseFrame("p4")
            .Note("P4 水牢转阶段消失且满 10s 后释放爆发")
            .Poll(ReleaseBurstWhenPrisonGone);
    }

    private static bool WaitForJobBurstStatus(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (!ctx.GetFlag("delayPrison"))
            return true;

        if (frame.HasPlayerStatus(HyperchargedStatusId))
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
            ctx.SetInt("prisonHoldStartMs", frame.Header.SampledAtMs);
            return true;
        }

        return false;
    }

    private static bool ReleaseBurstWhenPrisonGone(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (!ctx.GetFlag("prisonHoldArmed"))
            return true;

        if (frame.Header.SampledAtMs - ctx.GetInt("prisonHoldStartMs") >= 10_000
            && !frame.HasTargetableEnemy(WaterPrisonDataId))
        {
            ctx.ReleaseBurst();
            return true;
        }

        return false;
    }
}
