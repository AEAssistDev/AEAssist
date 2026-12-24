using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.WhiteMage;

[assembly: CombatRoutinePackage("AEAssist.ACR.WhiteMageAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>注册白魔法师与幻术家纯优先级循环。</summary>
public sealed class WhiteMagePackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.whm");
    private static readonly RotationId ConjurerRotationId = new("ai.cnj");
    private const byte ConjurerMaxLevel = 30;
    private static readonly ActionCatalog ConjurerCatalog = BuildConjurerCatalog();
    private static readonly Func<ICombatFrame, WhiteMageDebugMetrics> SampleMetrics = WhiteMageDebugPanel.Sample;
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.WhiteMageAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "White Mage", "AEAssist4", [JobId.WhiteMage],
            MinLevel: WhiteMagePolicy.MinLevel, MaxLevel: WhiteMagePolicy.MaxLevel),
        new(ConjurerRotationId, "Conjurer", "AEAssist4", [JobId.Conjurer],
            MinLevel: WhiteMagePolicy.MinLevel, MaxLevel: ConjurerMaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        var isConjurer = rotationId == ConjurerRotationId;
        if (!isConjurer && rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var expectedJob = isConjurer ? JobId.Conjurer : JobId.WhiteMage;
        var maxRuleLevel = isConjurer ? ConjurerMaxLevel : WhiteMagePolicy.MaxLevel;
        var policy = new WhiteMagePolicy(_host?.Services.Get<ICombatTimeline>(), expectedJob, maxRuleLevel);
        var targeting = new WhiteMageTargeting(policy);
        var monitor = new AcrDebugMonitor<WhiteMageDebugMetrics>(traceCapacity: 24);
        var debugPanel = new WhiteMageDebugPanel(monitor);
        var rotation = Rotation.Create()
            .ActionCatalog(isConjurer ? ConjurerCatalog : WhiteMageActions.Catalog)
            .Ui(isConjurer ? ConjurerSettings.Ui : WhiteMageSettings.Ui)
            .StandalonePanels(debugPanel)
            .AoeTargeting(targeting.Select)
            .Mitigation(policy.Healing.Mitigation)
            .OnEnter(_ =>
            {
                policy.Reset();
                monitor.Reset();
            })
            .OnUpdate((frame, _) =>
            {
                policy.ObserveFrame(frame);
                monitor.Observe(frame, SampleMetrics);
            })
            .Resolver(ResolverLane.Always, "white-mage-caress",
                (frame, context) => WhiteMageHealing.FollowTemperance(frame, context, expectedJob, maxRuleLevel))
            .Resolver(ResolverLane.Gcd, "white-mage-gcd", (frame, context) =>
            {
                var result = policy.Gcd(frame, context, out var ruleId);
                monitor.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, ruleId ?? "whm-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Ogcd, "white-mage-ogcd", (frame, context) =>
            {
                var result = policy.Ogcd(frame, context, out var ruleId);
                monitor.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, ruleId ?? "whm-ogcd", in result);
                return result;
            });

        if (!isConjurer)
        {
            rotation
                .Command("mit.party.temperance",
                    (frame, context) => WhiteMageCommands.MitPartyTemperance(frame, context, expectedJob, maxRuleLevel),
                    WhiteMageCommands.SpecTemperance)
                .Command("mit.party.liturgy",
                    (frame, context) => WhiteMageCommands.MitPartyLiturgy(frame, context, expectedJob, maxRuleLevel),
                    WhiteMageCommands.SpecLiturgy)
                .Command("mit.party.plenary",
                    (frame, context) => WhiteMageCommands.MitPartyPlenary(frame, context, expectedJob, maxRuleLevel),
                    WhiteMageCommands.SpecPlenary)
                .Command("mit.ally.benison",
                    (frame, context) => WhiteMageCommands.MitAllyBenison(frame, context, expectedJob, maxRuleLevel),
                    WhiteMageCommands.SpecBenison)
                .Command("mit.ally.aquaveil",
                    (frame, context) => WhiteMageCommands.MitAllyAquaveil(frame, context, expectedJob, maxRuleLevel),
                    WhiteMageCommands.SpecAquaveil)
                .Command("util.anti_kb",
                    (frame, context) => WhiteMageCommands.UtilAntiKb(frame, context, expectedJob, maxRuleLevel),
                    WhiteMageCommands.SpecAntiKb);
        }

        return rotation;
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;

    private static ActionCatalog BuildConjurerCatalog()
    {
        var allowed = WhiteMageActionTable.ForLevel(ConjurerMaxLevel)
            .Select(static action => action.ActionId)
            .ToHashSet();
        return new(WhiteMageActions.Catalog.Entries
            .Where(entry => entry.CanonicalId == 0 || allowed.Contains(entry.CanonicalId))
            .ToArray());
    }
}
