using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// π₀ 闭环决策宿主：每次 <see cref="Resolve"/> 在本世界上算当前车道的合法掩码（<see cref="Pi0Candidates.MaskFor"/>，
/// 场景禁用判据并入），按线性 softmax 模型 argmax 选类；NONE 与空掩码返回 NoDecision。
/// 动作经生产调度器的 <see cref="IntentBuild"/> 落地，与策略宿主走同一条提交管线。
/// 不读 BardPolicy、不读任何 frame 之外的策略状态；决策只来自 <see cref="Pi0Model"/> 与世界。
/// </summary>
public sealed class Pi0RotationHost : IRotationCallbackHost
{
    /// <summary>GCD 车道的解析键。</summary>
    public const string GcdKey = "Gcd:pi0";

    /// <summary>oGCD 车道的解析键。</summary>
    public const string OgcdKey = "Ogcd:pi0";

    private static readonly ResolverRegistration[] Registrations =
    [
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    private readonly SimulatedCombatWorld _world;
    private readonly Pi0Model _model;
    private readonly long _durationMs;
    private readonly Func<BardAction, bool>? _blocked;
    private readonly float[] _features = new float[Pi0Features.Count];

    /// <summary>构造：world 为本场世界；blocked 为场景禁用判据（null = 不禁用）。</summary>
    public Pi0RotationHost(SimulatedCombatWorld world, Pi0Model model, long durationMs, Func<BardAction, bool>? blocked = null)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _durationMs = durationMs;
        _blocked = blocked;
    }

    /// <summary>GCD 车道做出的动作次数（不含 NONE / 空掩码）。</summary>
    public int GcdActions { get; private set; }

    /// <summary>oGCD 车道做出的动作次数（不含 NONE）。</summary>
    public int OgcdActions { get; private set; }

    /// <summary>oGCD 车道选中 NONE 的次数。</summary>
    public int NoneChoices { get; private set; }

    /// <inheritdoc />
    public string Name => "pi0 (behavior-cloned linear softmax)";

    /// <inheritdoc />
    public string Author => "AEAssist4";

    /// <inheritdoc />
    public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];

    /// <inheritdoc />
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;

    /// <inheritdoc />
    public ActionCatalog ActionCatalog => BardActions.Catalog;

    /// <inheritdoc />
    public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
    {
        return resolverKey switch
        {
            GcdKey => Decide(Pi0Lane.Gcd),
            OgcdKey => Decide(Pi0Lane.Ogcd),
            _ => ResolverResult.NoDecision,
        };
    }

    private ResolverResult Decide(Pi0Lane lane)
    {
        var mask = Pi0Candidates.MaskFor(_world, lane, _blocked);
        if (mask == 0)
            return ResolverResult.NoDecision;

        Pi0Features.Fill(_world, lane, _durationMs, _features);
        var label = _model.Argmax(_features, mask);
        if (label == Pi0Candidates.NoneIndex)
        {
            NoneChoices++;
            return ResolverResult.NoDecision;
        }

        ref readonly var definition = ref BardActions.Of((BardAction)label);
        var target = definition.Target == ActionTargetCompatibility.Hostile
            ? ActionTarget.CurrentTarget
            : ActionTarget.Self;
        if (lane == Pi0Lane.Gcd)
        {
            GcdActions++;
            return IntentBuild.Gcd(definition.Key, target);
        }

        OgcdActions++;
        return IntentBuild.Ogcd(definition.Key, WeaveTiming.Asap, target);
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}

