using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Machinist;

namespace AEAssist.ACR.MachinistAI;

/// <summary>按人偶已运行时间和目标在场窗口评估自然收尾与提前结算。</summary>
internal static class MachinistOverdrive
{
    // 旧版宿主的职业库没有超档字段。仅通过共享动作目录查询，避免加载规则时中断整条能力技链。
    internal static readonly ActionCatalogKey Key = new("queen-overdrive");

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

        // 玩家受限时不能下令，人偶仍能输出。没有时间轴事实时沿用外部停手预告。
        var now = ctx.EffectiveNowMs;
        if (ctx.Timeline.IsDowntimeAt(now))
            return false;
        var targetLossMs = ctx.Timeline.HasFacts
            ? ctx.Timeline.NextUntargetableStartMs(now) - now ?? long.MaxValue
            : ctx.NextDowntimeInMs;
        var fightMs = ctx.FightRemainingMs;
        var stopMs = Math.Min(fightMs, targetLossMs);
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
        var latestOrderMs = Math.Min(stopMs, fightMs - DamageDelayMs) - finishMs;
        if (CanWaitForNextWeave(in ctx, Math.Min(latestOrderMs, robotMs - 1L)))
            return false;

        if (!MachinistActions.Catalog.TryGetEntry(Key, out var action))
            return false;

        var state = FrameQuery.Action(ctx.Frame, action.Key);
        return state is { ResolvedId: MachinistJobFacts.QueenOverdrive }
            && MachinistPolicy.Ready(state, action, ctx.Attack.NativeTarget)
            && TargetQuery.CanReach(ctx.Frame, action.Key, ctx.Attack.Target, MachinistJobFacts.OverdriveRangeYalms)
            && MachinistPolicy.UsesAutomaticBattery(ctx.CallbackContext, out _)
            && !ctx.WildfirePairReady
            && !PendingEffectQuery.IsActionOnDebounce(ctx.Frame, action.Key, MachinistJobFacts.OverdriveRecastMs);
    }

    private static bool CanWaitForNextWeave(in MachinistContext ctx, long latestOrderMs)
    {
        var lockMs = ctx.Frame.ExecutionWindow.WeaveLockBudgetMs ?? MachinistContext.DefaultWeaveLockBudgetMs;
        var gcdMs = ctx.OgcdNextGcdMs;
        var doubleWeave = ctx.HasSecondWeave;
        if (lockMs + (doubleWeave ? 0 : gcdMs) > latestOrderMs)
            return false;
        if (!ctx.Timeline.HasFacts)
            return true;

        // 同拍第二插遇到行动锁，解锁后仍要能放下超档的动作锁，不能挤掉下一拍战技。
        if (doubleWeave)
        {
            var secondMs = ctx.DowntimeEndInMs(lockMs) ?? lockMs;
            if (secondMs <= latestOrderMs && secondMs + lockMs + ctx.TimingMarginMs < gcdMs)
                return true;
        }

        // 跨拍先等战技实际可用，再从其动作锁结束处查连续停手，沿用当前阶段的时钟。
        var nextGcdMs = ctx.DowntimeEndInMs(gcdMs) ?? gcdMs;
        if (nextGcdMs > latestOrderMs - lockMs)
            return false;
        var nextWeaveMs = nextGcdMs + lockMs;
        return (ctx.DowntimeEndInMs(nextWeaveMs) ?? nextWeaveMs) <= latestOrderMs;
    }

    private static bool MissesNaturalFinish(in MachinistContext ctx, long stopMs, long robotMs)
    {
        var returnMs = ctx.DowntimeEndInMs(stopMs, targetOnly: true);
        if (returnMs is not { } restart)
            return false;
        if (restart >= ctx.FightRemainingMs)
            return true;
        if (restart < robotMs + (LastHitMs - MachinistJobFacts.QueenDurationMs) + ctx.TimingMarginMs)
            return false;

        // 超档会把下一次召唤锁住 15 秒。若回场更早，按停手前与回场后最多可用的回电战技核对余量。
        if (restart >= MachinistJobFacts.OverdriveRecastMs)
            return true;
        var gcd = ctx.Frame.ExecutionWindow.GcdDurationMs is > MachinistJobFacts.BlazingGcdMs and var measured
            ? measured : MachinistJobFacts.BaseGcdMs;
        var before = Math.Max(0, stopMs - ctx.OgcdNextGcdMs + gcd - 1) / gcd;
        var after = (MachinistJobFacts.OverdriveRecastMs - restart + gcd - 1) / gcd;
        return ctx.Gauge.Battery + (before + after) * MachinistJobFacts.ToolBattery <= MachinistJobFacts.GaugeMax;
    }
}
