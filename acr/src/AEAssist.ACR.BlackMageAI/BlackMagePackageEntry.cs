using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.BlackMage;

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
        var debugPanel = new BlackMageDebugPanel(policy);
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
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, _) => policy.Observe(frame))
            .Resolver(ResolverLane.Always, "blackmage-idle-ogcd", (frame, _) =>
                frame.ExecutionWindow is { CanSubmitOgcd: false, CanSubmitIdleOgcd: true }
                    ? policy.IdleOgcd(frame) : ResolverResult.NoDecision)
            .Resolver(ResolverLane.Pull, "blackmage-pull", (frame, _) =>
            {
                var result = policy.PickGcd(frame);
                policy.RecordDecision(frame.Header.SampledAtMs, ResolverLane.Pull, "blm-pull", in result);
                return result;
            })
            .Resolver(ResolverLane.Gcd, "blackmage-gcd", (frame, _) => policy.Gcd(frame))
            .Resolver(ResolverLane.Ogcd, "blackmage-ogcd", (frame, _) => policy.Ogcd(frame));
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
