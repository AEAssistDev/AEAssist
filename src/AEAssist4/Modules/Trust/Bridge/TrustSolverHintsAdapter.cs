using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Modules;

namespace AEAssist4.Trust;

/// <summary>
/// 将混合求解器输出转换为 <see cref="WorldHintsFrameOutput"/> 时所需的单帧辅助上下文（纯值类型，零堆分配）。
/// </summary>
public readonly struct TrustSolverHintsContext
{
    /// <summary>当前帧单调时间戳（毫秒），用于计算绝对冲击时刻。</summary>
    public long SampledAtMs { get; init; }

    /// <summary>内置移动控制器当前是否正在主动引导避险位移。</summary>
    public bool IsMovingToSafety { get; init; }

    /// <summary>距离下一次即将发生的击退剩余秒数（null 表示近期无击退）。</summary>
    public float? NextKnockbackInSec { get; init; }

    /// <summary>击退预警提前量（毫秒，默认 3000ms）。</summary>
    public long KnockbackLeadMs { get; init; }

    /// <summary>距离下一次全屏 AOE 的剩余秒数（可选）。</summary>
    public float? NextRaidwideInSec { get; init; }

    /// <summary>全屏减伤提前量（毫秒，默认 5000ms）。</summary>
    public long RaidwideLeadMs { get; init; }

    /// <summary>距离下一次死刑的剩余秒数（可选）。</summary>
    public float? NextTankBusterInSec { get; init; }

    /// <summary>死刑减伤提前量（毫秒，默认 5000ms）。</summary>
    public long TankBusterLeadMs { get; init; }

    /// <summary>可选显式覆盖玩家当前位置是否安全（为 null 时由 <see cref="SolverResult"/> 自动推导）。</summary>
    public bool? CurrentPositionSafeOverride { get; init; }

    /// <summary>目标突进安全性判定结果（null 表示不拦截）。</summary>
    public bool? IsDashSafe { get; init; }

    /// <summary>定距突进安全性判定结果（null 表示不拦截）。</summary>
    public bool? IsFixedDashSafe { get; init; }

    /// <summary>后跳安全性判定结果（null 表示不拦截）。</summary>
    public bool? IsBackdashSafe { get; init; }

    /// <summary>是否触发热病/冻结等全动作停手机制。</summary>
    public bool SuppressActions { get; init; }

    /// <summary>是否触发凝视等背对禁面向技能机制。</summary>
    public bool SuppressTargetFacingActions { get; init; }

    /// <summary>即将生效的特殊机制模式（热病 / 禁移动 / 冻结）。</summary>
    public WorldSpecialMode ImminentSpecialMode { get; init; }

    /// <summary>当前是否存在生效中的禁止朝向（凝视）。</summary>
    public bool ForbiddenDirectionsActive { get; init; }

    /// <summary>内置求解器是否声明当前副本模块活跃（默认由调用方置 true）。</summary>
    public bool HasActiveModule { get; init; }

    /// <summary>以默认提前量构造基础上下文。</summary>
    public static TrustSolverHintsContext Create(long sampledAtMs, bool isMovingToSafety = false) => new()
    {
        SampledAtMs = sampledAtMs,
        IsMovingToSafety = isMovingToSafety,
        KnockbackLeadMs = 3_000,
        RaidwideLeadMs = 5_000,
        TankBusterLeadMs = 5_000,
        HasActiveModule = true
    };
}

/// <summary>
/// 纯转换适配器：将 Wave 1 混合求解器输出 <see cref="SolverResult"/> 映射为宿主既有的
/// <see cref="WorldHints"/> 与 <see cref="WorldHintsFrameOutput"/>（驱动 <c>ExecutionHostState</c> 的
/// <c>HoldCasts</c> / <c>ForceCancelCast</c> / <c>KnockbackAtMs</c> 等字段），实现零改动兼容全部 23 职业 ACR。
/// 全程零堆分配。
/// </summary>
public static class TrustSolverHintsAdapter
{
    private const float MaxDerivedCastHorizonSec = 60f;
    private const float ImmediateMoveHoldThresholdSec = 0.05f;
    private const long DefaultAntiKnockbackFallbackWindowMs = 1_500;

    /// <summary>将求解器结果与帧上下文转换为独占模式的 <see cref="WorldHintsFrameOutput"/>。</summary>
    public static WorldHintsFrameOutput Convert(in SolverResult result, in TrustSolverHintsContext context)
    {
        var knockbackLeadMs = context.KnockbackLeadMs > 0 ? context.KnockbackLeadMs : 3_000L;
        var raidwideLeadMs = context.RaidwideLeadMs > 0 ? context.RaidwideLeadMs : 5_000L;
        var tankBusterLeadMs = context.TankBusterLeadMs > 0 ? context.TankBusterLeadMs : 5_000L;

        // 1. 最大允许读条时长：强断返回 0（仅允许瞬发）；否则取距必须移动的剩余宽裕毫秒向下取整。
        long? maxCastTimeMs;
        if (result.MustInterruptCast)
        {
            maxCastTimeMs = 0L;
        }
        else if (float.IsFinite(result.TimeUntilMandatoryMoveSec) && result.TimeUntilMandatoryMoveSec <= MaxDerivedCastHorizonSec)
        {
            maxCastTimeMs = result.TimeUntilMandatoryMoveSec <= 0f
                ? 0L
                : (long)MathF.Floor(result.TimeUntilMandatoryMoveSec * 1000f);
        }
        else
        {
            maxCastTimeMs = null;
        }

        // 2. 停读条（HoldCasts）与强断读条（ForceCancelCast）。
        var forceCancelCast = result.MustInterruptCast;
        var immediateMoveRequired = result.NeedsMove
            && float.IsFinite(result.TimeUntilMandatoryMoveSec)
            && result.TimeUntilMandatoryMoveSec <= ImmediateMoveHoldThresholdSec;
        var holdCasts = context.IsMovingToSafety || forceCancelCast || immediateMoveRequired;

        // 3. 击退预警绝对时间戳（供 FrameworkActionDecision 自动触发亲疏自行/沉稳咏唱）。
        long? knockbackAtMs = ComputeImpactAtMs(context.SampledAtMs, context.NextKnockbackInSec, knockbackLeadMs, forceInclude: result.WantAntiKnockback);
        if (knockbackAtMs is null && result.WantAntiKnockback)
            knockbackAtMs = context.SampledAtMs + Math.Min(knockbackLeadMs, DefaultAntiKnockbackFallbackWindowMs);

        var raidwideAtMs = ComputeImpactAtMs(context.SampledAtMs, context.NextRaidwideInSec, raidwideLeadMs, forceInclude: false);
        var tankBusterAtMs = ComputeImpactAtMs(context.SampledAtMs, context.NextTankBusterInSec, tankBusterLeadMs, forceInclude: false);

        // 4. 位置安全与位移技能安全。
        var isPositionSafe = context.CurrentPositionSafeOverride
            ?? (!result.NeedsMove && result.Tier != SolveTier.Unavoidable);
        var noMoveMode = context.ImminentSpecialMode == WorldSpecialMode.NoMovement;
        var isDashSafe = noMoveMode ? false : context.IsDashSafe;
        var isFixedDashSafe = noMoveMode ? false : context.IsFixedDashSafe;
        var isBackdashSafe = noMoveMode ? false : context.IsBackdashSafe;
        var suppressActions = context.SuppressActions
            || context.ImminentSpecialMode is WorldSpecialMode.Pyretic or WorldSpecialMode.Freezing;

        var worldHints = new WorldHints
        {
            IsAvailable = true,
            MaxCastTimeMs = maxCastTimeMs,
            ImminentSpecialMode = context.ImminentSpecialMode,
            ForbiddenDirectionsActive = context.ForbiddenDirectionsActive,
            IsPositionSafe = isPositionSafe,
            IsDashSafe = isDashSafe,
            IsFixedDashSafe = isFixedDashSafe,
            IsBackdashSafe = isBackdashSafe
        };

        return new WorldHintsFrameOutput(
            WorldHints: worldHints,
            HoldCasts: holdCasts,
            ForceCancelCast: forceCancelCast,
            SuppressActions: suppressActions,
            SuppressTargetFacingActions: context.SuppressTargetFacingActions,
            MaxCastTimeMs: maxCastTimeMs,
            RaidwideAtMs: raidwideAtMs,
            TankBusterAtMs: tankBusterAtMs,
            KnockbackAtMs: knockbackAtMs,
            HasActiveModule: context.HasActiveModule,
            IsExclusive: true);
    }

    private static long? ComputeImpactAtMs(long sampledAtMs, float? remainingSec, long leadMs, bool forceInclude)
    {
        if (remainingSec is not { } sec || !float.IsFinite(sec) || sec < 0f)
            return null;

        var remainingMs = (long)MathF.Floor(sec * 1000f);
        if (!forceInclude && remainingMs > leadMs)
            return null;

        return sampledAtMs + remainingMs;
    }
}
