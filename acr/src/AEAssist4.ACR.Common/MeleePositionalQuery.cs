using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;

namespace AEAssist4.ACR.Common;

/// <summary>近战六职业共用的下一发 GCD 期望身位统一推导与几何身位扇区判定原语（零堆分配）。</summary>
public static class MeleePositionalQuery
{
    private const float QuarterPi = MathF.PI * 0.25f;
    private const float ThreeQuarterPi = MathF.PI * 0.75f;

    /// <summary>自动真北默认末段插槽窗口兜底值（毫秒）：仅在宿主未提供动画锁预算时回退使用。</summary>
    public const long DefaultTrueNorthWeaveWindowMs = 950;

    /// <summary>自动真北在宿主最晚可行插槽之上预留的缓冲余量（毫秒）。</summary>
    public const long DefaultTrueNorthWeaveMarginMs = 100;

    /// <summary>自动真北默认防抖窗口（毫秒）：防止高延迟下服务端状态未落地前连交第二层充能。</summary>
    public const long DefaultTrueNorthDebounceMs = 1_500;

    /// <summary>距离停手低于该阈值（毫秒）时不开启自动真北，避免浪费充能。</summary>
    public const long DefaultTrueNorthMinDowntimeMs = 1_500;

    /// <summary>
    /// 校验当前帧是否满足身位预测前提：已进战、非 PvP、玩家存活、未持真北状态、
    /// 存在合法可攻击主目标且目标存活并具有身位方向（非全向单位）。
    /// </summary>
    public static bool CanEvaluate(ICombatFrame frame, uint trueNorthStatusId, out EntitySnapshot target)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.Encounter.InCombat != true
            || frame.Encounter.IsPvp == true
            || frame.Player.IsDead == true
            || (trueNorthStatusId != 0
                && FrameQuery.Status(frame, frame.Player.ObjectId, trueNorthStatusId) is { RemainingMs: null or > 0 })
            || !TargetQuery.TryAttackTarget(frame, out target, out _)
            || target.IsDead == true
            || target.IsOmnidirectional == true)
        {
            target = default;
            return false;
        }

        return true;
    }

    /// <summary>
    /// 在通过 <see cref="CanEvaluate"/> 前提后，从前瞻预测出的 GCD 决策解析实际动作 ID，
    /// 返回 <see cref="JobActionPositional.Of(uint)"/> 对应的身位常量或 <see cref="JobActionPositional.None"/>。
    /// </summary>
    public static byte FromPredictedGcd(
        ICombatFrame frame,
        uint trueNorthStatusId,
        in ResolverResult predictedGcd)
    {
        if (!CanEvaluate(frame, trueNorthStatusId, out _)
            || predictedGcd.Outcome != ResolverOutcome.Execute
            || predictedGcd.Intent.Kind != ActionKind.Gcd)
        {
            return JobActionPositional.None;
        }

        return FrameQuery.Action(frame, predictedGcd.Intent.ActionKey)?.ResolvedId is { } resolvedId
            ? JobActionPositional.Of(resolvedId)
            : JobActionPositional.None;
    }

    /// <summary>
    /// 计算玩家相对目标面向所在的 FF14 身位扇区：
    /// 正面 <c>[0°, 45°]</c> → <see cref="JobActionPositional.Front"/>，
    /// 背面 <c>[135°, 180°]</c> → <see cref="JobActionPositional.Rear"/>，
    /// 侧面 <c>(45°, 135°)</c> → <see cref="JobActionPositional.Flank"/>；
    /// 坐标或面向不可用、与圆心重合或含非有限值时返回 <see cref="JobActionPositional.None"/>。
    /// </summary>
    public static byte EvaluatePlayerSector(in PlayerSnapshot player, in EntitySnapshot target)
    {
        if (player.PositionYalms is not { } playerPos
            || target.PositionYalms is not { } targetPos
            || target.FacingRadians is not { } targetFacing
            || !Geometry.TryBearing(targetPos, playerPos, out var bearingFromTarget)
            || !Geometry.TryShortestTurn(targetFacing, bearingFromTarget, out var delta))
        {
            return JobActionPositional.None;
        }

        var absDelta = MathF.Abs(delta);
        if (absDelta >= ThreeQuarterPi)
            return JobActionPositional.Rear;
        if (absDelta <= QuarterPi)
            return JobActionPositional.Front;
        return JobActionPositional.Flank;
    }

    /// <summary>
    /// 判断玩家当前几何站位是否未满足下一发战技所需身位；
    /// 对全向目标、无身位技能或几何不可用场景保守返回 <c>false</c>。
    /// </summary>
    public static bool NeedsTrueNorth(in PlayerSnapshot player, in EntitySnapshot target, byte requiredPositional)
    {
        if (requiredPositional is not (JobActionPositional.Rear or JobActionPositional.Flank)
            || target.IsOmnidirectional == true)
        {
            return false;
        }

        var currentSector = EvaluatePlayerSector(in player, in target);
        return currentSector != JobActionPositional.None && currentSector != requiredPositional;
    }

    /// <summary>
    /// 按当前帧动画锁预算、估计延迟与安全余量动态计算自动真北的最晚触发窗口（毫秒），零堆分配。
    /// 宿主未提供有效预算时回退到 <see cref="DefaultTrueNorthWeaveWindowMs"/>。
    /// </summary>
    public static long ComputeTrueNorthWeaveWindowMs(
        in ExecutionWindow window,
        long weaveMarginMs = DefaultTrueNorthWeaveMarginMs)
    {
        if (window.WeaveLockBudgetMs is not > 0)
            return DefaultTrueNorthWeaveWindowMs;

        return window.WeaveLockBudgetMs.Value
            + Math.Max(0L, window.EstimatedLatencyMs.GetValueOrDefault())
            + Math.Max(0L, window.SafetyMarginMs.GetValueOrDefault())
            + Math.Max(0L, weaveMarginMs);
    }

    /// <summary>
    /// 快速预检当前帧是否处于可穿插自动真北的末段窗口且技能就绪（零堆分配，不触发 GCD 前瞻）。
    /// </summary>
    public static bool CanWeaveTrueNorth(
        ICombatFrame frame,
        in ActionCatalogEntry trueNorthAction,
        in EntitySnapshot target,
        long downtimeInMs = long.MaxValue,
        long? lateWeaveWindowMs = null,
        long debounceMs = DefaultTrueNorthDebounceMs)
    {
        if (frame.Encounter.InCombat != true
            || frame.Encounter.IsPvp == true
            || frame.Player.IsDead == true
            || target.IsDead == true
            || target.IsOmnidirectional == true)
        {
            return false;
        }

        var effectiveDowntimeMs = downtimeInMs;
        if (frame.WorldHints.IsAvailable && frame.WorldHints.NextDowntimeInMs is >= 0 and var hintDowntimeMs)
            effectiveDowntimeMs = Math.Min(effectiveDowntimeMs, hintDowntimeMs);

        if (effectiveDowntimeMs < DefaultTrueNorthMinDowntimeMs)
            return false;

        var executionWindow = frame.ExecutionWindow;
        var effectiveWeaveWindowMs = lateWeaveWindowMs ?? ComputeTrueNorthWeaveWindowMs(in executionWindow);
        if (executionWindow.RemainingWeaveCapacity < 1
            || (executionWindow.GcdRemainingMs ?? 0) > effectiveWeaveWindowMs)
        {
            return false;
        }

        if (FrameQuery.Status(frame, frame.Player.ObjectId, JobActionPositional.TrueNorthStatusId) is { RemainingMs: null or > 0 }
            || PendingEffectQuery.IsActionOnDebounce(frame, trueNorthAction.Key, debounceMs))
        {
            return false;
        }

        return ActionReadyQuery.IsReady(frame, in trueNorthAction);
    }
}
