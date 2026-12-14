using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Summoner;

[assembly: CombatRoutinePackage("AEAssist.ACR.SummonerAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.SummonerAI;

/// <summary>召唤师 PvE 轮转、倒计时起手、减伤与统一控制命令入口。</summary>
public sealed class SummonerPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.smn");
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.SummonerAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Summoner", "AEAssist4", [JobId.Summoner],
            MinLevel: SummonerJobFacts.MinLevel, MaxLevel: SummonerJobFacts.MaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new SummonerPolicy(_host?.Services.Get<ICombatTimeline>());
        var targeting = new SummonerTargeting(policy);
        var debugPanel = new SummonerDebugPanel(policy);
        return Rotation.Create()
            .ActionCatalog(SummonerActions.Catalog)
            .Ui(SummonerSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command("mit.party.addle", SummonerCommands.MitPartyAddle, SummonerCommands.SpecAddle)
            .Command("mit.self.radiant_aegis", SummonerCommands.MitSelfRadiantAegis, SummonerCommands.SpecRadiantAegis)
            .Command("util.anti_kb", SummonerCommands.UtilAntiKb, SummonerCommands.SpecSurecast)
            .Plans([SummonerOpener.Build()])
            .AoeTargeting(targeting.Select)
            .Mitigation(SummonerMitigation.Select)
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, _) => policy.Observe(frame))
            .Resolver(ResolverLane.Pull, "summoner-pull", (frame, context) =>
            {
                var result = policy.PickGcd(frame, context: context);
                // Pull 只负责自身准备，攻击由常规 GCD 规则按当前量谱选择。
                if (result.Outcome == ResolverOutcome.Execute && result.Intent.Target.Kind != ActionTargetKind.Self)
                    return ResolverResult.NoDecision;
                policy.RecordDecision(frame.Header.SampledAtMs, ResolverLane.Pull, "smn-pull", in result);
                return result;
            })
            .Resolver(ResolverLane.Always, "summoner-idle-ogcd", (frame, context) =>
                frame.ExecutionWindow is { CanSubmitOgcd: false, CanSubmitIdleOgcd: true }
                    ? policy.IdleOgcd(frame, context) : ResolverResult.NoDecision)
            .Resolver(ResolverLane.Gcd, "summoner-gcd", (frame, context) => policy.Gcd(frame, context))
            .Resolver(ResolverLane.Ogcd, "summoner-ogcd", (frame, context) => policy.Ogcd(frame, context));
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
