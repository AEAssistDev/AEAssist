using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Machinist;
using static AEAssist.ACR.MachinistAI.MachinistPolicy;

namespace AEAssist.ACR.MachinistAI;

/// <summary>自动人偶转场规划。只在临近最后一个能自然收尾的战技位时推演，平时仍按团辅安排。</summary>
internal static class MachinistQueenPlanner
{
    public static MachinistQueenDispatch? PlanTransition(
        in MachinistContext ctx, in MachinistMiniState state, ActionCatalogEntry? nextGcd)
    {
        if (state.Level < MachinistJobFacts.AutomatonQueenLevel)
            return null;

        var finishMs = (state.Level >= MachinistJobFacts.QueensGambitLevel
            ? MachinistOverdrive.LastHitMs : MachinistOverdrive.PileBunkerMs) + ctx.TimingMarginMs;
        var nextWeaveMs = state.GcdRemainingMs
            + (ctx.Frame.ExecutionWindow.WeaveLockBudgetMs ?? MachinistContext.DefaultWeaveLockBudgetMs);
        var stopMs = state.EffectiveRemainingMs;
        if (stopMs >= finishMs + nextWeaveMs)
            return null;

        var terminal = stopMs == state.FightRemainingMs;
        // 终战前连首击都来不及时，把最后的插槽让给能直接命中的能力技。暂离仍留出转场余量。
        var firstHitMs = MachinistOverdrive.FirstHitMs + ctx.TimingMarginMs;
        if (stopMs <= firstHitMs || (!terminal && stopMs <= DowntimeQueenHoldMs))
            return default(MachinistQueenDispatch);

        // 眼前即将超过上限，仍交给既有防溢规则裁决双插、枪管和爆发药。
        if (state.Battery + state.BatteryGainBeforeWeave > MachinistJobFacts.GaugeMax)
            return null;

        var resumeMs = !terminal && stopMs == state.NextDowntimeInMs ? ctx.DowntimeEndInMs(stopMs) : null;
        // 真正终战或回场后已来不及首击，不再留电。仅有停手预告时不猜测回场时间。
        if (terminal || resumeMs >= state.FightRemainingMs - firstHitMs)
            return new MachinistQueenDispatch(false, true);

        if (WouldOvercapBeforeReturn(in ctx, in state, nextGcd, resumeMs))
            return new MachinistQueenDispatch(false, true);

        // 能完整输出且不溢电时沿用团辅策略。预告晚到且只能打部分时，带电回场。
        return stopMs >= finishMs ? null : default(MachinistQueenDispatch);
    }

    private static bool WouldOvercapBeforeReturn(
        in MachinistContext ctx, in MachinistMiniState state, ActionCatalogEntry? nextGcd, long? resumeMs)
    {
        var budget = MachinistJobFacts.GaugeMax - state.Battery;
        var forecast = new BatteryForecast(in ctx, in state);
        var normalMs = ctx.NextNormalGcdDurationMs;
        long at = state.GcdRemainingMs;
        // 第一拍严格复用实际战技。后续只算能回电的工具和连击，不假设未来又开一轮爆发。
        while (at < state.EffectiveRemainingMs)
        {
            var action = at == state.GcdRemainingMs ? nextGcd : forecast.Next(at);
            budget -= forecast.Spend(action, at);
            if (budget < 0)
                return true;
            at += action == MachinistActions.HeatShot || action == MachinistActions.Crossbow
                ? MachinistJobFacts.BlazingGcdMs : normalMs;
        }

        if (resumeMs is not { } resume || resume >= state.FightRemainingMs)
            return false;

        // 回场先打战技才有召唤插槽。若中间只短暂接敌，首击也来不及，则继续算至下一次回场。
        var now = ctx.EffectiveNowMs;
        at = Math.Max(at, resume);
        var secondStop = ctx.Timeline.NextDowntimeStartMs(now, now + resume) - now;
        if (secondStop is { } stop && stop <= resume + DowntimeQueenHoldMs && stop < state.FightRemainingMs)
        {
            for (; at < stop; at += normalMs)
            {
                budget -= forecast.Spend(forecast.Next(at), at);
                if (budget < 0)
                    return true;
            }
            if (ctx.Timeline.DowntimeEndMs(now, now + stop) is not { } end)
                return false;
            resume = end - now;
            at = Math.Max(at, resume);
        }
        var lockMs = ctx.Frame.ExecutionWindow.WeaveLockBudgetMs ?? MachinistContext.DefaultWeaveLockBudgetMs;
        if (at >= state.FightRemainingMs || at - resume >= lockMs + ctx.TimingMarginMs)
            return false;
        var first = forecast.Next(at);
        budget -= forecast.Spend(first, at);
        if (first == MachinistActions.ChainSaw && state.Level >= MachinistJobFacts.ExcavatorLevel
            && !ctx.CanWeaveAfterNormalGcd && at + normalMs < state.FightRemainingMs)
            budget -= MachinistJobFacts.ToolBattery;
        return budget < 0;
    }

    /// <summary>只存当前帧可见的回转和连击，按可打的战技位扣除工具占用。不会修改量谱或实际选招。</summary>
    private struct BatteryForecast
    {
        private long _anchorMs;
        private long _sawMs;
        private long _drillMs;
        private long _excavatorUntil;
        private long _fullMetalUntil;
        private long _comboUntil;
        private int _combo;
        private readonly bool _canCombo;
        private readonly bool _canExcavate;
        private readonly long _heatUntil;

        public BatteryForecast(in MachinistContext ctx, in MachinistMiniState state)
        {
            var frame = ctx.Frame;
            var target = ctx.Attack.NativeTarget;
            _anchorMs = ReadyForGcd(frame, MachinistActions.Anchor, target, state.AnchorCdMs)
                ? state.AnchorCdMs : long.MaxValue;
            _sawMs = ReadyForGcd(frame, MachinistActions.ChainSaw, target, state.ChainSawCdMs)
                ? state.ChainSawCdMs : long.MaxValue;
            _drillMs = state.Level >= MachinistJobFacts.EnhancedDrillLevel
                && state.DrillCharges == 0 && state.DrillNextChargeMs < int.MaxValue
                ? state.DrillNextChargeMs + MachinistJobFacts.DrillRecastMs
                : DrillChargeCapMs(FrameQuery.Action(frame, MachinistActions.Drill.Key));
            _canExcavate = state.Level >= MachinistJobFacts.ExcavatorLevel && !state.AoeDisabled;
            _excavatorUntil = _canExcavate
                ? FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.ExcavatorReady) ?? 0
                : 0;
            _fullMetalUntil = state.FullMetalLeftMs;
            var stacks = FrameQuery.Status(frame, frame.Player.ObjectId, MachinistJobFacts.OverheatedStatus)?.Stacks
                ?? MachinistJobFacts.OverheatStacks;
            _heatUntil = state.IsOverheated && !ctx.IsLastOverheatStackSpent
                ? Math.Min(ctx.Gauge.OverheatRemainingMs, state.GcdRemainingMs + stacks * MachinistJobFacts.BlazingGcdMs)
                : 0;
            _canCombo = !state.IsPack && ReadyForGcd(frame, MachinistActions.Split, target, state.GcdMs)
                && ReadyForGcd(frame, MachinistActions.Slug, target, state.GcdMs)
                && ReadyForGcd(frame, MachinistActions.Clean, target, state.GcdMs);
            _comboUntil = frame.Player.Combo?.RemainingMs ?? 0;
            _combo = frame.Player.Combo?.LastActionId switch
            {
                MachinistJobFacts.HeatedSplitShot => 1,
                MachinistJobFacts.HeatedSlugShot => 2,
                _ => 0
            };
        }

        public readonly ActionCatalogEntry? Next(long at)
        {
            if (at < _heatUntil)
                return MachinistActions.HeatShot;
            if (at >= _anchorMs)
                return MachinistActions.Anchor;
            if (at >= _drillMs)
                return MachinistActions.Drill;
            if (at < _excavatorUntil)
                return MachinistActions.Excavator;
            if (at >= _sawMs)
                return MachinistActions.ChainSaw;
            if (at < _fullMetalUntil)
                return MachinistActions.FullMetal;
            if (!_canCombo)
                return null;
            return (at < _comboUntil ? _combo : 0) switch
            {
                1 => MachinistActions.Slug,
                2 => MachinistActions.Clean,
                _ => MachinistActions.Split
            };
        }

        public int Spend(ActionCatalogEntry? action, long at)
        {
            if (action == MachinistActions.Anchor)
                _anchorMs = at + MachinistJobFacts.AirAnchorRecastMs;
            else if (action == MachinistActions.ChainSaw)
            {
                _sawMs = at + MachinistJobFacts.ChainSawRecastMs;
                if (_canExcavate)
                    _excavatorUntil = at + MachinistJobFacts.ReadyDurationMs;
            }
            else if (action == MachinistActions.Drill && _drillMs < long.MaxValue - MachinistJobFacts.DrillRecastMs)
                _drillMs = Math.Max(at, _drillMs) + MachinistJobFacts.DrillRecastMs;
            else if (action == MachinistActions.Excavator)
                _excavatorUntil = 0;
            else if (action == MachinistActions.FullMetal)
                _fullMetalUntil = 0;
            else if (action == MachinistActions.Slug || action == MachinistActions.Split)
            {
                _combo = action == MachinistActions.Slug ? 2 : 1;
                _comboUntil = at + MachinistJobFacts.ComboDurationMs;
            }
            else if (action == MachinistActions.Clean)
                _combo = 0;
            return BatteryGain(action);
        }
    }
}
