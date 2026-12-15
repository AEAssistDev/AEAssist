using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.BlackMage;

[assembly: CombatRoutinePackage("AEAssist.ACR.BlackMageAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.BlackMageAI;

/// <summary>黑魔法师 PvE 轮转、减伤、控制命令与倒计时起手入口。</summary>
public sealed class BlackMagePackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.BlackMageAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(new("ai.blm"), "Black Mage", "AEAssist4", [JobId.BlackMage],
            MinLevel: BlackMageJobFacts.MinLevel, MaxLevel: BlackMageJobFacts.MaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId.Value != "ai.blm")
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new BlackMagePolicy(_host?.Services.Get<ICombatTimeline>());
        var targeting = new BlackMageTargeting(policy);
        var debugMonitor = new AcrDebugMonitor<BlackMageDebugMetrics>();
        var debugPanel = new BlackMageDebugPanel(debugMonitor);
        return Rotation.Create()
            .ActionCatalog(BlackMageActions.Catalog)
            .Ui(BlackMageSettings.Ui)
            .StandalonePanels(debugPanel)
            .Plans([BlackMageOpener.Build()])
            .AoeTargeting(targeting.Select)
            .Mitigation(BlackMageMitigation.Select)
            .Command(BlackMageCommands.CommandMitPartyAddle, BlackMageCommands.MitPartyAddle, BlackMageCommands.SpecMitPartyAddle)
            .Command(BlackMageCommands.CommandMitSelfManaward, BlackMageCommands.MitSelfManaward, BlackMageCommands.SpecMitSelfManaward)
            .Command(BlackMageCommands.CommandUtilAntiKb, BlackMageCommands.UtilAntiKb, BlackMageCommands.SpecUtilAntiKb)
            .OnEnter(_ =>
            {
                policy.Reset();
                debugMonitor.Reset();
            })
            .OnUpdate((frame, _) =>
            {
                policy.Observe(frame);
                debugMonitor.Observe(frame, BlackMageDebugPanel.SampleMetrics);
            })
            .Resolver(ResolverLane.Pull, "blackmage-pull", (frame, context) =>
            {
                var result = policy.Pull(frame, context);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Pull, "blm-pull", in result);
                return result;
            })
            .Resolver(ResolverLane.Always, "blackmage-idle-ogcd", (frame, context) =>
            {
                if (frame.ExecutionWindow is not { CanSubmitOgcd: false, CanSubmitIdleOgcd: true })
                    return ResolverResult.NoDecision;
                var result = policy.IdleOgcd(frame, context, out var ruleId);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Always, ruleId ?? "blm-idle-ogcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "blackmage-gcd", (frame, context) =>
            {
                var result = policy.Gcd(frame, context, out var ruleId);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, ruleId ?? "blm-gcd", in result);
                return result;
            })
            .Resolver(ResolverLane.Ogcd, "blackmage-ogcd", (frame, context) =>
            {
                var result = policy.Ogcd(frame, context, out var ruleId);
                debugMonitor.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, ruleId ?? "blm-ogcd", in result);
                return result;
            });
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
