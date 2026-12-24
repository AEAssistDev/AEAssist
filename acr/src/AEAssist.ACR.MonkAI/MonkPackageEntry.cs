using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Monk;

[assembly: CombatRoutinePackage("AEAssist.ACR.MonkAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.MonkAI;

/// <summary>注册覆盖 PvE 等级同步的武僧与格斗家纯优先级循环。</summary>
public sealed class MonkPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.mnk");
    private static readonly RotationId PugilistRotationId = new("ai.pgl");
    private const byte PugilistMaxLevel = 30;
    private static readonly ActionCatalog PugilistCatalog = BuildPugilistCatalog();
    private ICombatRoutineHostAbilities? _host;

    private static ActionCatalog BuildPugilistCatalog()
    {
        var allowed = MonkActionTable.ForLevel(PugilistMaxLevel)
            .Select(static action => action.ActionId)
            .ToHashSet();
        return new(MonkActions.Catalog.Entries
            .Where(entry => allowed.Contains(entry.CanonicalId))
            .ToArray());
    }

    public PackageId PackageId => new("AEAssist.ACR.MonkAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Monk", "AEAssist4", [JobId.Monk],
            MinLevel: MonkJobFacts.MinLevel, MaxLevel: MonkJobFacts.MaxLevel),
        new(PugilistRotationId, "Pugilist", "AEAssist4", [JobId.Pugilist],
            MinLevel: MonkJobFacts.MinLevel, MaxLevel: PugilistMaxLevel)
    ];

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;

    public Rotation CreateRotation(RotationId rotationId)
    {
        var isPugilist = rotationId == PugilistRotationId;
        if (!isPugilist && rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var expectedJob = isPugilist ? JobId.Pugilist : JobId.Monk;
        var maxRuleLevel = isPugilist ? PugilistMaxLevel : MonkJobFacts.MaxLevel;
        var policy = new MonkPolicy(_host?.Services.Get<ICombatTimeline>(), expectedJob,
            allowMissingGauge: isPugilist, maxRuleLevel: maxRuleLevel);
        var targeting = new MonkTargeting(policy);
        var debugMonitor = new AcrDebugMonitor<MonkDebugMetrics>();
        var debugPanel = new MonkDebugPanel(debugMonitor);

        var rotation = Rotation.Create()
            .ActionCatalog(isPugilist ? PugilistCatalog : MonkActions.Catalog)
            .Ui(isPugilist ? PugilistSettings.Ui : MonkSettings.Ui)
            .StandalonePanels(debugPanel)
            .AoeTargeting(targeting.Select)
            .Facts(new RotationFactDeclaration("melee.desired_positional", RotationFactKind.Int64))
            .Command("mit.party.feint", (frame, _) => MonkCommands.MitPartyFeint(frame, expectedJob, maxRuleLevel), MonkCommands.SpecFeint)
            .Mitigation((frame, _, request) => MonkMitigation.Select(frame, request, expectedJob, maxRuleLevel))
            .OnEnter(_ =>
            {
                policy.Reset();
                debugMonitor.Reset();
            })
            .OnUpdate((frame, context) =>
            {
                policy.Observe(frame);
                debugMonitor.Observe(frame, MonkDebugPanel.Sample);
                context.TrySetFact("melee.desired_positional", SettingValue.FromInt64(policy.EvaluateDesiredPositional(frame, context)));
            })
            .Events((ev, frame, _) => policy.OnExecutionEvent(ev, frame))
            .Resolver(ResolverLane.Pull, "monk-pull", (frame, context) => policy.Pull(frame, context))
            .Resolver(ResolverLane.Always, "monk-idle-ogcd", (frame, context) =>
            {
                if (frame.ExecutionWindow is not { CanSubmitOgcd: false, CanSubmitIdleOgcd: true })
                    return ResolverResult.NoDecision;
                var result = policy.IdleOgcd(frame, context, out var ruleId);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Always, ruleId ?? "mnk-idle-ogcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "monk-gcd", (frame, context) =>
            {
                var result = policy.Gcd(frame, context, out var ruleId);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, ruleId ?? "mnk-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Ogcd, "monk-ogcd", (frame, context) =>
            {
                var result = policy.Ogcd(frame, context, out var ruleId);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, ruleId ?? "mnk-ogcd", in result);
                return result;
            });

        return isPugilist ? rotation : rotation
            .ManagesAutoTrueNorth()
            .Command("mit.party.mantra", MonkCommands.MitPartyMantra, MonkCommands.SpecMantra)
            .Command("mit.self.riddle_of_earth", MonkCommands.MitSelfRiddleOfEarth, MonkCommands.SpecRiddleOfEarth)
            .Command("util.true_north", MonkCommands.UtilTrueNorth, MonkCommands.SpecTrueNorth)
            .Command("util.anti_kb", MonkCommands.UtilAntiKb, MonkCommands.SpecArmsLength);
    }
}
