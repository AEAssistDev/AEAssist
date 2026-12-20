using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Machinist;

namespace AEAssist.ACR.MachinistAI;

/// <summary>按人偶已运行时间和目标在场窗口评估自然收尾与提前结算。</summary>
internal static class MachinistOverdrive
{
    // 从召唤确认计时的首击、打桩枪和王室对撞机估值，包含普通寻敌与动作调度余量。
    internal const long FirstHitMs = 6_000;
    internal const long PileBunkerMs = MachinistJobFacts.QueenDurationMs + 2_000;
    internal const long LastHitMs = MachinistJobFacts.QueenDurationMs + 4_000;

    // 最晚按一拳的调度时间、两次收尾间隔和额外余量估算提前结算，终战另留伤害生效时间。
    private const long PunchMs = 1_500;
    private const long FinisherGapMs = 2_000;
    private const long ForcedFinishMs = PunchMs + FinisherGapMs + 500;
    private const long DamageDelayMs = 2_000;

    internal static bool ShouldUse(in MachinistContext ctx)
    {
        var robotMs = ctx.Gauge.RobotRemainingMs;
        if (!ctx.HasGauge || !ctx.Gauge.IsRobotActive || ctx.Level < MachinistJobFacts.QueensGambitLevel
            || robotMs <= 0 || robotMs > MachinistJobFacts.QueenDurationMs - MachinistJobFacts.QueenRecastMs
            || !ctx.Burst || ctx.Frame.Encounter.InCombat != true || ctx.Frame.ExecutionWindow.RemainingWeaveCapacity < 1)
            return false;

        // 只认终战或全场停手。当前目标单独退场、玩家被锁、回场后仍可能打出自然收尾时不截断人偶。
        var fightMs = ctx.FightRemainingMs;
        var stopMs = Math.Min(fightMs, ctx.NextDowntimeInMs);
        var finishMs = ForcedFinishMs + ctx.TimingMarginMs;
        if (stopMs < finishMs || fightMs < finishMs + DamageDelayMs || ctx.TargetDespawnRemainingMs < stopMs
            || stopMs >= robotMs + FinisherGapMs)
            return false;

        // 若打桩枪可能自然命中，最多牺牲三拳才有净收益。同电量对撞机威力 390–780，三拳 360–720。
        if (stopMs >= robotMs && robotMs > 3 * PunchMs)
            return false;
        if (stopMs < fightMs && !MissesNaturalFinish(in ctx, stopMs, robotMs))
            return false;

        // 下一插仍赶得上就多留一拳。不要把超档插到野火和配对超荷之间。
        var window = ctx.Frame.ExecutionWindow;
        var nextWeaveMs = (window.WeaveLockBudgetMs ?? MachinistContext.DefaultWeaveLockBudgetMs)
            + (ctx.HasSecondWeave ? 0 : ctx.OgcdNextGcdMs);
        if (robotMs > nextWeaveMs && stopMs >= nextWeaveMs + finishMs && fightMs >= nextWeaveMs + finishMs + DamageDelayMs)
            return false;

        var action = MachinistActions.Overdrive;
        var state = FrameQuery.Action(ctx.Frame, action.Key);
        return state is { ResolvedId: MachinistJobFacts.QueenOverdrive }
            && MachinistPolicy.Ready(state, action, ctx.Attack.NativeTarget)
            && TargetQuery.CanReach(ctx.Frame, action.Key, ctx.Attack.Target, MachinistJobFacts.OverdriveRangeYalms)
            && MachinistPolicy.UsesAutomaticBattery(ctx.CallbackContext, out _)
            && !ctx.WildfirePairReady
            && !PendingEffectQuery.IsActionOnDebounce(ctx.Frame, action.Key, MachinistJobFacts.OverdriveRecastMs);
    }

    private static bool MissesNaturalFinish(in MachinistContext ctx, long stopMs, long robotMs)
    {
        var returnMs = ctx.DowntimeEndInMs(stopMs, targetOnly: true);
        if (returnMs is not { } restart || restart < robotMs + (LastHitMs - MachinistJobFacts.QueenDurationMs) + ctx.TimingMarginMs)
            return false;

        // 超档会把下一次召唤锁住 15 秒。若回场更早，按停手前与回场后最多可用的回电战技核对余量。
        if (restart >= MachinistJobFacts.OverdriveRecastMs || restart >= ctx.FightRemainingMs)
            return true;
        var gcd = ctx.Frame.ExecutionWindow.GcdDurationMs is > MachinistJobFacts.BlazingGcdMs and var measured
            ? measured : MachinistJobFacts.BaseGcdMs;
        var before = Math.Max(0, stopMs - ctx.OgcdNextGcdMs + gcd - 1) / gcd;
        var after = (MachinistJobFacts.OverdriveRecastMs - restart + gcd - 1) / gcd;
        return ctx.Gauge.Battery + (before + after) * MachinistJobFacts.ToolBattery <= MachinistJobFacts.GaugeMax;
    }
}
