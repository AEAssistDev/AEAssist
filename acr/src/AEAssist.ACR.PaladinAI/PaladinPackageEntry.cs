using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Paladin;

[assembly: CombatRoutinePackage("AEAssist.ACR.PaladinAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.PaladinAI;

/// <summary>注册覆盖 PvE 等级同步的骑士与剑术师循环。</summary>
public sealed class PaladinPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.pld");
    private static readonly RotationId GladiatorRotationId = new("ai.gla");
    private const byte GladiatorMaxLevel = 30;
    private static readonly ActionCatalog GladiatorCatalog = BuildGladiatorCatalog();
    private readonly AcrTimelineView _timeline = new();
    private ICombatRoutineHostAbilities? _host;
    private ICombatTimeline? _timelineSource;

    private static ActionCatalog BuildGladiatorCatalog()
    {
        var allowed = PaladinActionTable.ForLevel(GladiatorMaxLevel)
            .Select(static action => action.ActionId)
            .ToHashSet();
        return new(PaladinActions.Catalog.Entries
            .Where(entry => allowed.Contains(entry.CanonicalId))
            .ToArray());
    }

    public PackageId PackageId => new("AEAssist.ACR.PaladinAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Paladin", "AEAssist4", [JobId.Paladin], MinLevel: 1, MaxLevel: 100),
        new(GladiatorRotationId, "Gladiator", "AEAssist4", [JobId.Gladiator], MinLevel: 1, MaxLevel: GladiatorMaxLevel)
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
        var isGladiator = rotationId == GladiatorRotationId;
        if (!isGladiator && rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        _timelineSource ??= _host?.Services.Get<ICombatTimeline>();
        _timeline.Refresh(_timelineSource);
        var monitor = new AcrDebugMonitor<PaladinDebugMetrics>();
        var debugPanel = new PaladinDebugPanel(monitor);
        var expectedJob = isGladiator ? JobId.Gladiator : JobId.Paladin;
        var maxRuleLevel = isGladiator ? GladiatorMaxLevel : (byte)100;
        var policy = new PaladinPolicy(expectedJob, maxRuleLevel);
        var motion = new MotionStateTracker();
        var motionObserved = false;
        var targeting = new PaladinTargeting(policy, _timeline, () => motionObserved ? motion : null);

        var rotation = Rotation.Create()
            .ActionCatalog(isGladiator ? GladiatorCatalog : PaladinActions.Catalog)
            .Ui(isGladiator ? GladiatorSettings.Ui : PaladinSettings.Ui)
            .StandalonePanels(debugPanel)
            .AoeTargeting(targeting.Select)
            .Mitigation((frame, context, request) =>
                PaladinDefense.Mitigation(frame, context, request, expectedJob, maxRuleLevel))
            .TankBusterMitigation(
                (frame, context, request) =>
                    PaladinDefense.TankBusterMitigation(frame, context, request, _timeline, expectedJob, maxRuleLevel),
                includePartyTargets: true)
            .OnEnter(_ =>
            {
                _timeline.Refresh(_timelineSource);
                monitor.Reset();
                policy.Reset();
                motion.Reset();
                motionObserved = false;
            })
            .OnUpdate((frame, lifecycle) =>
            {
                _ = lifecycle;
                _timeline.Refresh(_timelineSource);
                policy.Observe(frame, _timeline);
                monitor.Observe(frame, PaladinDebugPanel.Sampler);
                motion.Observe(frame, TargetQuery.TryAttackTarget(frame, out _, out _));
                motionObserved = true;
            })
            .Resolver(ResolverLane.Pull, "paladin-pull", (frame, context) =>
            {
                var spec = policy.EnmitySpecForRotation;
                var result = TankDungeonEnmity.Pull(frame, context, in spec);
                monitor.Record(frame.Header.SampledAtMs, ResolverLane.Pull, "pld-pull", in result);
                return result;
            })
            .Resolver(ResolverLane.Always, "paladin-idle-enmity-ogcd", (frame, context) =>
            {
                var spec = policy.EnmitySpecForRotation;
                var result = TankDungeonEnmity.IdleOgcd(frame, context, in spec);
                monitor.Record(frame.Header.SampledAtMs, ResolverLane.Always, "pld-idle-enmity", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "paladin-enmity-gcd", (frame, context) =>
            {
                var spec = policy.EnmitySpecForRotation;
                var result = TankDungeonEnmity.Gcd(frame, context, in spec);
                monitor.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, "pld-enmity-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "paladin-gcd", (frame, context) =>
            {
                var result = policy.Gcd(frame, context, _timeline, out var ruleId, motionObserved ? motion : null);
                monitor.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, ruleId ?? "pld-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Ogcd, "paladin-ogcd", (frame, context) =>
            {
                var result = policy.Ogcd(frame, context, _timeline, out var ruleId, motionObserved ? motion : null);
                monitor.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, ruleId ?? "pld-ogcd", in result);
                return result;
            });

        if (isGladiator)
        {
            return rotation
                .Command("mit.party.reprisal", (frame, context) => PaladinCommands.MitPartyReprisal(frame, context, expectedJob, maxRuleLevel), PaladinCommands.SpecMitPartyReprisal)
                .Command("mit.self.rampart", (frame, context) => PaladinCommands.MitSelfRampart(frame, context, expectedJob, maxRuleLevel), PaladinCommands.SpecMitSelfRampart)
                .Command("util.interrupt", (frame, context) => PaladinCommands.UtilInterrupt(frame, context, expectedJob, maxRuleLevel), PaladinCommands.SpecUtilInterrupt);
        }

        return rotation
            .Command(PaladinCommands.ShirkOtherTank, PaladinCommands.SpecShirkOtherTank)
            .Command("mit.party.reprisal", (frame, context) => PaladinCommands.MitPartyReprisal(frame, context, expectedJob, maxRuleLevel), PaladinCommands.SpecMitPartyReprisal)
            .Command("mit.party.divine_veil", PaladinCommands.MitPartyDivineVeil, PaladinCommands.SpecMitPartyDivineVeil)
            .Command("mit.party.passage_of_arms", PaladinCommands.MitPartyPassageOfArms, PaladinCommands.SpecMitPartyPassageOfArms)
            .Command("mit.self.rampart", (frame, context) => PaladinCommands.MitSelfRampart(frame, context, expectedJob, maxRuleLevel), PaladinCommands.SpecMitSelfRampart)
            .Command("mit.self.sentinel", PaladinCommands.MitSelfSentinel, PaladinCommands.SpecMitSelfSentinel)
            .Command("mit.self.sheltron", PaladinCommands.MitSelfSheltron, PaladinCommands.SpecMitSelfSheltron)
            .Command("mit.self.bulwark", PaladinCommands.MitSelfBulwark, PaladinCommands.SpecMitSelfBulwark)
            .Command("mit.self.hallowed_ground", PaladinCommands.MitSelfHallowedGround, PaladinCommands.SpecMitSelfHallowedGround)
            .Command("mit.ally.intervention", PaladinCommands.MitAllyIntervention, PaladinCommands.SpecMitAllyIntervention)
            .Command("mit.ally.cover", PaladinCommands.MitAllyCover, PaladinCommands.SpecMitAllyCover)
            .Command("util.anti_kb", PaladinCommands.UtilAntiKb, PaladinCommands.SpecUtilAntiKb)
            .Command("util.interrupt", (frame, context) => PaladinCommands.UtilInterrupt(frame, context, expectedJob, maxRuleLevel), PaladinCommands.SpecUtilInterrupt);
    }
}
