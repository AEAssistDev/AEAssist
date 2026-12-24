using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Summoner;
using static AEAssist4.Jobs.Summoner.SummonerActions;

[assembly: CombatRoutinePackage("AEAssist.ACR.SummonerAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.SummonerAI;

/// <summary>召唤师/秘术家 PvE 轮转、倒计时起手、减伤与统一控制命令入口。</summary>
public sealed class SummonerPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.smn");
    private static readonly RotationId ArcanistRotationId = new("ai.acn");
    private const byte BaseClassMaxLevel = 30;
    private static readonly ActionCatalog ArcanistCatalog = BuildArcanistCatalog();
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.SummonerAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Summoner", "AEAssist4", [JobId.Summoner],
            MinLevel: SummonerJobFacts.MinLevel, MaxLevel: SummonerJobFacts.MaxLevel),
        new(ArcanistRotationId, "Arcanist", "AEAssist4", [JobId.Arcanist],
            MinLevel: SummonerJobFacts.MinLevel, MaxLevel: BaseClassMaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        var isArcanist = rotationId == ArcanistRotationId;
        if (!isArcanist && rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var expectedJob = isArcanist ? JobId.Arcanist : JobId.Summoner;
        var maxRuleLevel = isArcanist ? BaseClassMaxLevel : SummonerJobFacts.MaxLevel;
        var policy = new SummonerPolicy(_host?.Services.Get<ICombatTimeline>(), expectedJob,
            allowMissingGauge: isArcanist, maxRuleLevel: maxRuleLevel);
        var targeting = new SummonerTargeting(policy);
        var debugMonitor = new AcrDebugMonitor<SummonerDebugMetrics>();
        var debugPanel = new SummonerDebugPanel(debugMonitor);
        var rotation = Rotation.Create()
            .ActionCatalog(isArcanist ? ArcanistCatalog : SummonerActions.Catalog)
            .Ui(isArcanist ? ArcanistSettings.Ui : SummonerSettings.Ui)
            .StandalonePanels(debugPanel)
            .AoeTargeting(targeting.Select)
            .Mitigation((frame, context, request) =>
                SummonerMitigation.Select(frame, context, request, expectedJob, maxRuleLevel))
            .OnEnter(_ =>
            {
                policy.Reset();
                debugMonitor.Reset();
            })
            .OnUpdate((frame, _) =>
            {
                policy.Observe(frame);
                debugMonitor.Observe(frame, SummonerDebugPanel.SampleMetrics);
            })
            .Resolver(ResolverLane.Pull, "summoner-pull", (frame, context) =>
            {
                var result = policy.PickGcd(frame, out var ruleId, context: context);
                // Pull 只负责自身准备，攻击由常规 GCD 规则按当前量谱选择。
                if (result.Outcome == ResolverOutcome.Execute && result.Intent.Target.Kind != ActionTargetKind.Self)
                    return ResolverResult.NoDecision;
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Pull, ruleId ?? "smn-pull", in result);
                return result;
            })
            .Resolver(ResolverLane.Always, "summoner-idle-ogcd", (frame, context) =>
            {
                if (frame.ExecutionWindow is not { CanSubmitOgcd: false, CanSubmitIdleOgcd: true })
                    return ResolverResult.NoDecision;
                var result = policy.IdleOgcd(frame, context, out var ruleId);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Always, ruleId ?? "smn-idle-ogcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "summoner-gcd", (frame, context) =>
            {
                var result = policy.Gcd(frame, context, out var ruleId);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, ruleId ?? "smn-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Ogcd, "summoner-ogcd", (frame, context) =>
            {
                var result = policy.Ogcd(frame, context, out var ruleId);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, ruleId ?? "smn-ogcd", in result);
                return result;
            });

        if (isArcanist)
        {
            rotation = rotation.Command(
                "mit.party.addle",
                (frame, context) => SummonerCommands.MitPartyAddle(frame, context, JobId.Arcanist, BaseClassMaxLevel),
                SummonerCommands.SpecAddle);
        }
        else
        {
            rotation = rotation
                .Command(
                    "mit.party.addle",
                    (frame, context) => SummonerCommands.MitPartyAddle(frame, context, JobId.Summoner, maxRuleLevel),
                    SummonerCommands.SpecAddle)
                .Command(
                    "mit.self.radiant_aegis",
                    (frame, context) => SummonerCommands.MitSelfRadiantAegis(frame, context, JobId.Summoner, maxRuleLevel),
                    SummonerCommands.SpecRadiantAegis)
                .Command(
                    "util.anti_kb",
                    (frame, context) => SummonerCommands.UtilAntiKb(frame, context, JobId.Summoner, maxRuleLevel),
                    SummonerCommands.SpecSurecast)
                .Plans([SummonerOpener.Build()]);
        }

        return rotation;
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;

    private static ActionCatalog BuildArcanistCatalog()
    {
        var allowed = SummonerActionTable.ForLevel(BaseClassMaxLevel)
            .SelectMany(static action => new[] { action.ActionId, action.CanonicalId })
            .Where(static id => id != 0)
            .ToHashSet();
        return new(SummonerActions.Catalog.Entries
            .Where(entry => entry.CanonicalId == 0 || allowed.Contains(entry.CanonicalId))
            .ToArray());
    }
}
