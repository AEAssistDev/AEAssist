using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.BlueMage;

[assembly: CombatRoutinePackage("AEAssist.ACR.BlueMageAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.BlueMageAI;

/// <summary>青魔法师（Lv 1–80 设限职业）PvE 循环入口。</summary>
public sealed class BlueMagePackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.blu");
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.BlueMageAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Blue Mage", "AEAssist4", [JobId.BlueMage],
            MinLevel: BlueMageJobFacts.MinLevel, MaxLevel: BlueMageJobFacts.MaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new BlueMagePolicy(_host?.Services.Get<ICombatTimeline>());
        var targeting = new BlueMageTargeting(policy);
        var debugPanel = new BlueMageDebugPanel(policy);
        return Rotation.Create()
            .ActionCatalog(BlueMageActions.Catalog)
            .Ui(BlueMageSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command(BlueMageCommands.CommandAddle, BlueMageCommands.MitPartyAddle, BlueMageCommands.SpecAddle)
            .Command(BlueMageCommands.CommandGobskin, BlueMageCommands.MitPartyGobskin, BlueMageCommands.SpecGobskin)
            .Command(BlueMageCommands.CommandDiamondback, BlueMageCommands.MitSelfDiamondback, BlueMageCommands.SpecDiamondback)
            .Command(BlueMageCommands.CommandExuviation, BlueMageCommands.UtilCleanseExuviation, BlueMageCommands.SpecExuviation)
            .Command(BlueMageCommands.CommandSurecast, BlueMageCommands.UtilAntiKb, BlueMageCommands.SpecSurecast)
            .AoeTargeting(targeting.Select)
            .Mitigation(policy.Mitigation.Select)
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, _) => policy.Observe(frame))
            .Resolver(ResolverLane.Pull, "blue-mage-pull", policy.Pull)
            .Resolver(ResolverLane.Always, "blue-mage-idle-ogcd", (frame, context) =>
                frame.ExecutionWindow is { CanSubmitOgcd: false, CanSubmitIdleOgcd: true }
                    ? policy.IdleOgcd(frame, context) : ResolverResult.NoDecision)
            .Resolver(ResolverLane.Gcd, "blue-mage-gcd", policy.Gcd)
            .Resolver(ResolverLane.Ogcd, "blue-mage-ogcd", policy.Ogcd);
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
