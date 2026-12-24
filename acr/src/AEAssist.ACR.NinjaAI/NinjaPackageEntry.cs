using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Ninja;

[assembly: CombatRoutinePackage("AEAssist.ACR.NinjaAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.NinjaAI;

/// <summary>注册覆盖 1–100 级国服 PvE 的忍者循环包，并提供 1–30 级双剑士 rotation。</summary>
public sealed class NinjaPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.nin");
    private static readonly RotationId RogueRotationId = new("ai.rog");
    private const byte RogueMaxLevel = 30;
    private static readonly ActionCatalog RogueCatalog = BuildRogueCatalog();
    private readonly AcrTimelineView _timeline = new();
    private ICombatRoutineHostAbilities? _host;
    private ICombatTimeline? _timelineSource;

    private static ActionCatalog BuildRogueCatalog()
    {
        var allowed = NinjaActionTable.ForLevel(RogueMaxLevel)
            .Select(static action => action.ActionId)
            .ToHashSet();
        return new(NinjaActions.Catalog.Entries
            .Where(entry => allowed.Contains(entry.CanonicalId))
            .ToArray());
    }

    public PackageId PackageId => new("AEAssist.ACR.NinjaAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Ninja", "AEAssist4", [JobId.Ninja],
            MinLevel: NinjaJobFacts.MinLevel, MaxLevel: NinjaJobFacts.MaxLevel),
        new(RogueRotationId, "Rogue", "AEAssist4", [JobId.Rogue],
            MinLevel: NinjaJobFacts.MinLevel, MaxLevel: RogueMaxLevel)
    ];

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
        var isRogue = rotationId == RogueRotationId;
        if (!isRogue && rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        _timelineSource ??= _host?.Services.Get<ICombatTimeline>();
        _timeline.Refresh(_timelineSource);
        var expectedJob = isRogue ? JobId.Rogue : JobId.Ninja;
        var maxRuleLevel = isRogue ? RogueMaxLevel : NinjaJobFacts.MaxLevel;
        var policy = new NinjaPolicy(expectedJob, maxRuleLevel);
        var commands = new NinjaCommands(expectedJob, maxRuleLevel);
        policy.AttachCommands(commands);
        var debugMonitor = new AcrDebugMonitor<NinjaDebugMetrics>();
        var debugPanel = new NinjaDebugPanel(debugMonitor);
        var motion = new MotionStateTracker();
        var motionObserved = false;
        var targeting = new NinjaTargeting(policy, _timeline, () => motionObserved ? motion : null);

        var rotation = Rotation.Create()
            .ActionCatalog(isRogue ? RogueCatalog : NinjaActions.Catalog)
            .Ui(isRogue ? RogueSettings.Ui : NinjaSettings.Ui)
            .StandalonePanels(debugPanel)
            .AoeTargeting(targeting.Select)
            .Facts(new RotationFactDeclaration("melee.desired_positional", RotationFactKind.Int64))
            .Command(NinjaCommands.CommandFeint, commands.MitPartyFeint, NinjaCommands.SpecFeint)
            .Mitigation((frame, context, request) =>
                NinjaMitigation.Select(frame, context, request, expectedJob, maxRuleLevel))
            .OnEnter(_ =>
            {
                _timeline.Refresh(_timelineSource);
                policy.Reset();
                commands.Reset();
                debugMonitor.Reset();
                motion.Reset();
                motionObserved = false;
            })
            .OnUpdate((frame, context) =>
            {
                _timeline.Refresh(_timelineSource);
                policy.Observe(frame, _timeline);
                debugMonitor.Observe(frame, NinjaDebugPanel.Sample);
                motion.Observe(frame, TargetQuery.TryAttackTarget(frame, out _, out _));
                motionObserved = true;
                context.TrySetFact(
                    "melee.desired_positional",
                    SettingValue.FromInt64(policy.EvaluateDesiredPositional(frame, context, _timeline, motion)));
            })
            .Resolver(ResolverLane.Pull, "ninja-pull", (frame, context) =>
            {
                var result = policy.Pull(frame, context, out var ruleId);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Pull, ruleId ?? "nin-pull", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "ninja-gcd", (frame, context) =>
            {
                var result = policy.Gcd(frame, context, _timeline, out var ruleId, motionObserved ? motion : null);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, ruleId ?? "nin-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Ogcd, "ninja-ogcd", (frame, context) =>
            {
                var result = policy.Ogcd(frame, context, _timeline, out var ruleId, motionObserved ? motion : null);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, ruleId ?? "nin-ogcd", in result);
                return result;
            });

        return isRogue ? rotation : rotation
            .ManagesAutoTrueNorth()
            .Command(NinjaCommands.CommandShadeShift, commands.MitSelfShadeShift, NinjaCommands.SpecShadeShift)
            .Command(NinjaCommands.CommandTrueNorth, commands.UtilTrueNorth, NinjaCommands.SpecTrueNorth)
            .Command(NinjaCommands.CommandAntiKb, commands.UtilAntiKb, NinjaCommands.SpecAntiKb);
    }
}
