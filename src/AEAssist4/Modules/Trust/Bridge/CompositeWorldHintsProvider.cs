using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Modules;

namespace AEAssist4.Trust;

/// <summary>
/// 外部世界机制提示源标记接口（用于在保持 <c>BossModRebornIpc</c> 内部可见性的同时由 DI 注入给组合提供方与调度服务）。
/// </summary>
public interface IExternalWorldHintsSource : IWorldHintsProvider
{
}

/// <summary>
/// 将既有 <see cref="BossModRebornIpc"/> 适配为 <see cref="IWorldHintsProvider"/>，保持 100% 既有 BMR 行为不变。
/// </summary>
[Service(typeof(IExternalWorldHintsSource))]
internal sealed class BossModRebornWorldHintsAdapter : IExternalWorldHintsSource
{
    private readonly BossModRebornIpc _ipc;
    private readonly Configuration _configuration;

    /// <summary>初始化 BMR 世界提示适配器。</summary>
    public BossModRebornWorldHintsAdapter(BossModRebornIpc ipc, Configuration configuration)
    {
        _ipc = ipc;
        _configuration = configuration;
    }

    /// <summary>底层共享的 <see cref="BossModRebornIpc"/> 单例（供 <c>CombatRoutineService</c> 复用同一缓存与订阅）。</summary>
    internal BossModRebornIpc Ipc => _ipc;

    /// <inheritdoc />
    public int Priority => 0;

    /// <inheritdoc />
    public bool IsActiveFor(in CombatFrame frame)
        => _configuration.CombatRoutine.BossModIntegrationEnabled
            && frame.Encounter is { DutyState: DutyState.InProgress, IsPvp: false };

    /// <inheritdoc />
    public WorldHintsFrameOutput Evaluate(in CombatFrame frame, in WorldHintsReadOptions options)
    {
        if (!_configuration.CombatRoutine.BossModIntegrationEnabled)
        {
            _ipc.Reset();
            return default;
        }

        var hints = _ipc.Read(
            in frame,
            options.SkipDashSafetyActionIds,
            options.RaidwideLeadMs,
            options.TankBusterLeadMs,
            options.KnockbackLeadMs);

        return new WorldHintsFrameOutput(
            WorldHints: hints.WorldHints,
            HoldCasts: hints.HoldCasts,
            ForceCancelCast: hints.ForceCancelCast,
            SuppressActions: hints.SuppressActions,
            SuppressTargetFacingActions: hints.SuppressTargetFacingActions,
            MaxCastTimeMs: hints.MaxCastTimeMs,
            RaidwideAtMs: hints.RaidwideAtMs,
            TankBusterAtMs: hints.TankBusterAtMs,
            KnockbackAtMs: hints.KnockbackAtMs,
            ShouldCleanseMask: hints.ShouldCleanseMask,
            TankBusterPlayersMask: hints.TankBusterPlayersMask,
            ForbiddenDirectionsNextInMs: hints.ForbiddenDirectionsNextInMs,
            HasActiveModule: hints.HasActiveModule,
            IsExclusive: false);
    }

    /// <inheritdoc />
    public bool IsPositionSafe(in CombatFrame frame, Vector3 destination)
        => !_configuration.CombatRoutine.BossModIntegrationEnabled || _ipc.IsPositionSafe(in frame, destination);

    /// <inheritdoc />
    public bool IsDashSafe(in CombatFrame frame, Vector3 from, Vector3 to)
        => !_configuration.CombatRoutine.BossModIntegrationEnabled || _ipc.IsDashSafe(in frame, from, to);

    /// <inheritdoc />
    public void Reset() => _ipc.Reset();
}

/// <summary>
/// 组合世界机制提示提供方：汇聚内置 Trust 求解器通道（<see cref="TrustWorldHintsChannel"/>）与外部 BossModReborn 通道。
/// 严格执行互斥原则：内置求解器激活时独占 <see cref="WorldHints"/> 与宿主执行控制权（不叠加 BMR 双重 <c>HoldCasts</c>/<c>ForceCancelCast</c>）；
/// 未激活时无缝回退给外部 BMR，保持既有行为 100% 不变。
/// </summary>
[Service(typeof(IWorldHintsProvider))]
public sealed class CompositeWorldHintsProvider : IWorldHintsProvider
{
    private readonly TrustWorldHintsChannel _trustChannel;
    private readonly IWorldHintsProvider? _fallbackProvider;
    private bool _fallbackWasEvaluated;

    /// <summary>DI 构造入口：装配内置 Trust 发布槽与共享 BMR 外部适配源。</summary>
    public CompositeWorldHintsProvider(
        TrustWorldHintsChannel trustChannel,
        IExternalWorldHintsSource? externalFallback = null)
        : this(trustChannel, (IWorldHintsProvider?)externalFallback)
    {
    }

    /// <summary>供单测或自定义次级提示提供方使用的内部构造入口（避免与 DI 唯一公共构造产生歧义或环依赖）。</summary>
    internal CompositeWorldHintsProvider(
        TrustWorldHintsChannel trustChannel,
        IWorldHintsProvider? fallbackProvider)
    {
        ArgumentNullException.ThrowIfNull(trustChannel);
        _trustChannel = trustChannel;
        _fallbackProvider = fallbackProvider;
    }

    /// <summary>内置 Trust 求解器当前是否独占激活。</summary>
    public bool IsTrustSolverActive => _trustChannel.IsTrustSolverActive;

    /// <inheritdoc />
    public int Priority => 100;

    /// <inheritdoc />
    public bool IsActiveFor(in CombatFrame frame)
    {
        if (frame.Encounter.IsPvp == true)
            return false;

        if (_trustChannel.IsTrustSolverActive)
            return true;

        return _fallbackProvider is not null && _fallbackProvider.IsActiveFor(in frame);
    }

    /// <inheritdoc />
    public WorldHintsFrameOutput Evaluate(in CombatFrame frame, in WorldHintsReadOptions options)
    {
        if (frame.Encounter.IsPvp == true)
        {
            ResetFallbackIfNeeded();
            return default;
        }

        // 互斥原则：内置 Trust 求解器激活时独占写入权，绝不调用或叠加次级 BMR 通道。
        if (_trustChannel.IsTrustSolverActive)
        {
            ResetFallbackIfNeeded();
            return _trustChannel.LatestOutput with { IsExclusive = true };
        }

        if (_fallbackProvider is null || !_fallbackProvider.IsActiveFor(in frame))
        {
            ResetFallbackIfNeeded();
            return default;
        }

        _fallbackWasEvaluated = true;
        return _fallbackProvider.Evaluate(in frame, in options);
    }

    /// <inheritdoc />
    public bool IsPositionSafe(in CombatFrame frame, Vector3 destination)
    {
        if (frame.Encounter.IsPvp == true)
            return true;

        if (_trustChannel.IsTrustSolverActive)
            return _trustChannel.IsPositionSafe(in frame, destination);

        return _fallbackProvider?.IsPositionSafe(in frame, destination) ?? true;
    }

    /// <inheritdoc />
    public bool IsDashSafe(in CombatFrame frame, Vector3 from, Vector3 to)
    {
        if (frame.Encounter.IsPvp == true)
            return true;

        if (_trustChannel.IsTrustSolverActive)
            return _trustChannel.IsDashSafe(in frame, from, to);

        return _fallbackProvider?.IsDashSafe(in frame, from, to) ?? true;
    }

    /// <inheritdoc />
    public void Reset()
    {
        _fallbackProvider?.Reset();
        _fallbackWasEvaluated = false;
    }

    private void ResetFallbackIfNeeded()
    {
        if (!_fallbackWasEvaluated)
            return;

        _fallbackProvider?.Reset();
        _fallbackWasEvaluated = false;
    }
}
