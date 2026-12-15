using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Dancer;

[assembly: CombatRoutinePackage("AEAssist.ACR.DancerAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.DancerAI;

/// <summary>舞者 PvE 轮转与倒计时起手入口。</summary>
public sealed class DancerPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.dnc");
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.DancerAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Dancer", "AEAssist4", [JobId.Dancer],
            MinLevel: DancerJobFacts.MinLevel, MaxLevel: DancerJobFacts.MaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new DancerPolicy(_host?.Services.Get<ICombatTimeline>());
        var targeting = new DancerTargeting(policy);
        var debugPanel = new DancerDebugPanel(policy);
        return Rotation.Create()
            .ActionCatalog(DancerActions.Catalog)
            .Ui(DancerSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command("mit.party.shield_samba", DancerCommands.MitPartyShieldSamba, DancerCommands.SpecShieldSamba)
            .Command("mit.party.improvisation", DancerCommands.MitPartyImprovisation, DancerCommands.SpecImprovisation)
            .Command("mit.party.curing_waltz", DancerCommands.MitPartyCuringWaltz, DancerCommands.SpecCuringWaltz)
            .Command("util.anti_kb", DancerCommands.UtilAntiKb, DancerCommands.SpecArmsLength)
            .Command("util.interrupt", DancerCommands.UtilInterrupt, DancerCommands.SpecInterrupt)
            .Plans([DancerOpener.Build()])
            .AoeTargeting(targeting.Select)
            .Mitigation(DancerMitigation.Select)
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, _) => policy.Observe(frame))
            .Resolver(ResolverLane.Pull, "dancer-pull", (frame, context) => policy.Pull(frame, context))
            .Resolver(ResolverLane.Always, "dancer-idle-ogcd", (frame, context) =>
                frame.ExecutionWindow is { CanSubmitOgcd: false, CanSubmitIdleOgcd: true }
                    ? policy.IdleOgcd(frame, context) : ResolverResult.NoDecision)
            .Resolver(ResolverLane.Gcd, "dancer-gcd", (frame, context) => policy.Gcd(frame, context))
            .Resolver(ResolverLane.Ogcd, "dancer-ogcd", (frame, context) => policy.Ogcd(frame, context));
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
