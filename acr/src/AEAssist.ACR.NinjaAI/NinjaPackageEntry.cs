using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Ninja;

[assembly: CombatRoutinePackage("AEAssist.ACR.NinjaAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.NinjaAI;

/// <summary>注册覆盖 1–100 级国服 PvE 的忍者循环包。</summary>
public sealed class NinjaPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.nin");
    private readonly AcrTimelineView _timeline = new();
    private ICombatRoutineHostAbilities? _host;
    private ICombatTimeline? _timelineSource;

    public PackageId PackageId => new("AEAssist.ACR.NinjaAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
        [new(RotationId, "Ninja", "AEAssist4", [JobId.Ninja], MinLevel: NinjaJobFacts.MinLevel, MaxLevel: NinjaJobFacts.MaxLevel)];

    public void Start(ICombatRoutineHostAbilities host)
    {
        _host = host;
        _timelineSource = host.Services.Get<ICombatTimeline>();
        _timeline.Refresh(_timelineSource);
    }

    public void Stop()
    {
        _host = null;
        _timelineSource = null;
        _timeline.Reset();
    }

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        _timelineSource ??= _host?.Services.Get<ICombatTimeline>();
        _timeline.Refresh(_timelineSource);
        var policy = new NinjaPolicy();
        var debugState = new NinjaDebugState();
        var debugPanel = new NinjaDebugPanel(debugState);
        var motion = new MotionStateTracker();
        var motionObserved = false;

        return Rotation.Create()
            .ActionCatalog(NinjaActions.Catalog)
            .Ui(NinjaSettings.Ui)
            .StandalonePanels(debugPanel)
            .Facts(new RotationFactDeclaration("melee.desired_positional", RotationFactKind.Int64))
            .Command(NinjaCommands.CommandFeint, NinjaCommands.MitPartyFeint, NinjaCommands.SpecFeint)
            .Command(NinjaCommands.CommandShadeShift, NinjaCommands.MitSelfShadeShift, NinjaCommands.SpecShadeShift)
            .Command(NinjaCommands.CommandTrueNorth, NinjaCommands.UtilTrueNorth, NinjaCommands.SpecTrueNorth)
            .Command(NinjaCommands.CommandAntiKb, NinjaCommands.UtilAntiKb, NinjaCommands.SpecAntiKb)
            .Mitigation(NinjaMitigation.Select)
            .OnEnter(_ =>
            {
                _timeline.Refresh(_timelineSource);
                policy.Reset();
                debugState.Reset();
                motion.Reset();
                motionObserved = false;
            })
            .OnUpdate((frame, context) =>
            {
                _timeline.Refresh(_timelineSource);
                policy.Observe(frame);
                debugState.Observe(frame);
                motion.Observe(frame, TargetQuery.TryAttackTarget(frame, out _, out _));
                motionObserved = true;
                try
                {
                    context.SetFact(
                        "melee.desired_positional",
                        SettingValue.FromInt64(policy.EvaluateDesiredPositional(frame, context, _timeline, motion)));
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("named-value sink", StringComparison.Ordinal))
                {
                    // 最小测试上下文未挂载命名值面时静默跳过。
                }
            })
            .Resolver(ResolverLane.Pull, "ninja-pull", (frame, context) =>
            {
                var result = policy.Pull(frame, context);
                debugState.Record(frame.Header.SampledAtMs, ResolverLane.Pull, "nin-pull", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "ninja-gcd", (frame, context) =>
            {
                var result = policy.Gcd(frame, context, _timeline, motionObserved ? motion : null);
                debugState.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, "nin-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Ogcd, "ninja-ogcd", (frame, context) =>
            {
                var result = policy.Ogcd(frame, context, _timeline, motionObserved ? motion : null);
                debugState.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, "nin-ogcd", in result);
                return result;
            });
    }
}
