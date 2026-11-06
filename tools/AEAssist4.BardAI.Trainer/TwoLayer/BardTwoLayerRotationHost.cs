using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>
/// **生产形状的两层宿主**：把 <see cref="BardTwoLayerResolver"/> 包成调度器认识的 rotation 回调面。
///
/// <para>
/// 与 <see cref="TwoLayerRoutineHost"/> 的区别是"谁做决定"：那个宿主直接把
/// <see cref="GreedyExecutor"/> 接到世界上（G0/G1/G2/模型的读数臂），这个宿主走的是
/// 生产用的那条链——约束集、死亡恢复、伶牙俐齿安全、织入预算、预拉标志全在 resolver 里。
/// 影子对照必须用它，否则对照的是"简化臂 vs 影子臂"，而不是"生产装配 vs 影子臂"。
/// </para>
/// <para>
/// **控制层必须由调用方共享**：`BardEpisodeRunner` 在每场开跑前把场景（关爆发 / 关 DoT / 禁用名单）
/// 写进它持有一份 <see cref="BardControl"/>，而 resolver 的约束生产链读的是同一个对象。
/// 两份控制层会让"关掉爆发"这个场景在新链上完全不生效，`ControlViolations` 立刻非零。
/// </para>
/// </summary>
public sealed class BardTwoLayerRotationHost : IRotationCallbackHost
{
    /// <summary>GCD 车道的解析键。</summary>
    public const string GcdKey = "Gcd:two-layer-policy";

    /// <summary>oGCD 车道的解析键。</summary>
    public const string OgcdKey = "Ogcd:two-layer-policy";

    private static readonly ResolverRegistration[] Registrations =
    [
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    private readonly BardTwoLayerResolver _resolver;

    // 配置是快照，换时间轴时整体替换（`BardTwoLayerConfig` 是纯值记录）。
    private BardTwoLayerConfig _config;

    /// <summary>构造：控制层与约束集必须是生产那一份（与 <see cref="BardPolicy"/> 的装配同形）。</summary>
    /// <param name="control">这一场的控制层；场景开关就写在它上面。</param>
    /// <param name="constraints">生产约束集；不给则自建一份并挂给控制层。</param>
    /// <param name="net">L2 位策略；不给则读包里嵌入的那一份。</param>
    /// <param name="timeline">这一场的时间轴（与影子臂同一份）。</param>
    /// <param name="ironJawsSafetyMs">伶牙俐齿安全冗余的初值。</param>
    /// <param name="directiveSource">位图来源替换接缝（对照用；生产传 null 走 <paramref name="net"/>）。</param>
    public BardTwoLayerRotationHost(
        BardControl control,
        PlanConstraintSet? constraints = null,
        DirectiveNet? net = null,
        BardTimeline? timeline = null,
        long ironJawsSafetyMs = BardSafetyPolicy.DefaultIronJawsSafetyMs,
        BardDirectiveSource? directiveSource = null)
    {
        ArgumentNullException.ThrowIfNull(control);
        _resolver = new BardTwoLayerResolver(
            new BardObservation(),
            control,
            new BardSessionMemory(),
            new BardRecoveryController(),
            new BardDiagnostics(),
            constraints ?? new PlanConstraintSet(),
            net ?? DirectivePolicyResource.Load(),
            directiveSource);
        _config = new BardTwoLayerConfig
        {
            Timeline = timeline ?? BardTimeline.Empty,
            IronJawsSafetyMs = ironJawsSafetyMs,
        };
    }

    /// <summary>底下的执行面（影子对照要读它的诊断计数）。</summary>
    public BardTwoLayerResolver Resolver => _resolver;

    /// <summary>这一场的时间轴；换轴时直接改 <see cref="BardTwoLayerConfig"/> 的快照。</summary>
    public BardTimeline Timeline
    {
        get => _config.Timeline;
        set => _config = _config with { Timeline = value };
    }

    /// <inheritdoc />
    public string Name => "two-layer policy (resolver)";

    /// <inheritdoc />
    public string Author => "AEAssist4";

    /// <inheritdoc />
    public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];

    /// <inheritdoc />
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;

    /// <inheritdoc />
    public ActionCatalog ActionCatalog => BardActions.Catalog;

    /// <inheritdoc />
    public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => resolverKey switch
    {
        GcdKey => _resolver.ResolveGcd(frame, null, in _config),
        OgcdKey => _resolver.ResolveOgcd(frame, null, in _config),
        _ => ResolverResult.NoDecision,
    };

    /// <inheritdoc />
    public void Dispose()
    {
    }
}

