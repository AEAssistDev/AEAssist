using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Dragoon;

[assembly: CombatRoutinePackage("AEAssist.ACR.DragoonAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.DragoonAI;

/// <summary>国服 7.58 龙骑士/枪术师 PvE 轮转、时间轴命令与开怪入口。</summary>
public sealed class DragoonPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.drg");
    private static readonly RotationId LancerRotationId = new("ai.lnc");
    private const byte LancerMaxLevel = 30;
    private static readonly ActionCatalog LancerCatalog = BuildLancerCatalog();
    private ICombatRoutineHostAbilities? _host;

    private static ActionCatalog BuildLancerCatalog()
    {
        var allowed = DragoonActionTable.ForLevel(LancerMaxLevel)
            .Select(static action => action.ActionId)
            .ToHashSet();
        return new(DragoonActions.Catalog.Entries
            .Where(entry => allowed.Contains(entry.CanonicalId))
            .ToArray());
    }

    public PackageId PackageId => new("AEAssist.ACR.DragoonAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Dragoon", "AEAssist4", [JobId.Dragoon],
            MinLevel: DragoonJobFacts.MinLevel, MaxLevel: DragoonJobFacts.MaxLevel),
        new(LancerRotationId, "Lancer", "AEAssist4", [JobId.Lancer],
            MinLevel: DragoonJobFacts.MinLevel, MaxLevel: LancerMaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        var isLancer = rotationId == LancerRotationId;
        if (!isLancer && rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var expectedJob = isLancer ? JobId.Lancer : JobId.Dragoon;
        var maxRuleLevel = isLancer ? LancerMaxLevel : DragoonJobFacts.MaxLevel;
        var allowMissingGauge = isLancer;
        var policy = new DragoonPolicy(_host?.Services.Get<ICombatTimeline>(), expectedJob,
            allowMissingGauge, maxRuleLevel);
        var targeting = new DragoonTargeting(policy);
        var debugMonitor = new AcrDebugMonitor<DragoonDebugMetrics>();
        var debugPanel = new DragoonDebugPanel(debugMonitor);
        var rotation = Rotation.Create()
            .ActionCatalog(isLancer ? LancerCatalog : DragoonActions.Catalog)
            .Ui(isLancer ? LancerSettings.Ui : DragoonSettings.Ui)
            .StandalonePanels(debugPanel)
            .Facts(new RotationFactDeclaration("melee.desired_positional", RotationFactKind.Int64))
            .Command(DragoonCommands.CommandMitPartyFeint,
                (frame, context) => DragoonCommands.MitPartyFeint(frame, context, expectedJob, maxRuleLevel, allowMissingGauge),
                DragoonCommands.SpecFeint)
            .AoeTargeting(targeting.Select)
            .Mitigation((frame, context, request) =>
                DragoonMitigation.Select(frame, context, request, expectedJob, maxRuleLevel, allowMissingGauge))
            .OnEnter(_ =>
            {
                policy.Reset();
                debugMonitor.Reset();
            })
            .OnUpdate((frame, context) =>
            {
                policy.Observe(frame);
                debugMonitor.Observe(frame, DragoonDebugPanel.Sample);
                context.TrySetFact("melee.desired_positional", SettingValue.FromInt64(policy.EvaluateDesiredPositional(frame, context)));
            })
            .Resolver(ResolverLane.Gcd, "dragoon-gcd", (frame, context) =>
            {
                var result = policy.Gcd(frame, context, out var ruleId);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, ruleId ?? "drg-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Ogcd, "dragoon-ogcd", (frame, context) =>
            {
                var result = policy.Ogcd(frame, context, out var ruleId);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, ruleId ?? "drg-ogcd", in result);
                return result;
            });

        return isLancer ? rotation : rotation
            .Command(DragoonCommands.CommandUtilTrueNorth, (frame, context) => DragoonCommands.UtilTrueNorth(frame, context), DragoonCommands.SpecTrueNorth)
            .Command(DragoonCommands.CommandUtilAntiKb, (frame, context) => DragoonCommands.UtilAntiKb(frame, context), DragoonCommands.SpecArmsLength);
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
