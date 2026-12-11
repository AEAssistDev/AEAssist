using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Sage;

[assembly: CombatRoutinePackage("AEAssist.ACR.SageAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.SageAI;

/// <summary>注册适用于 1–100 级 PvE 等级同步的贤者战斗循环。</summary>
public sealed class SagePackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.sge");
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.SageAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
        [new(RotationId, "Sage", "AEAssist4", [JobId.Sage], MinLevel: 1, MaxLevel: 100)];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new SagePolicy(_host?.Services.Get<ICombatTimeline>());
        var debugPanel = new SageDebugPanel(policy);
        return Rotation.Create()
            .ActionCatalog(SageActions.Catalog)
            .Ui(SageSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command("mit.party.kerachole", SageCommands.MitPartyKerachole, SageCommands.SpecKerachole)
            .Command("mit.party.holos", SageCommands.MitPartyHolos, SageCommands.SpecHolos)
            .Command("mit.party.panhaima", SageCommands.MitPartyPanhaima, SageCommands.SpecPanhaima)
            .Command("mit.party.philosophia", SageCommands.MitPartyPhilosophia, SageCommands.SpecPhilosophia)
            .Command("mit.ally.taurochole", SageCommands.MitAllyTaurochole, SageCommands.SpecTaurochole)
            .Command("mit.ally.haima", SageCommands.MitAllyHaima, SageCommands.SpecHaima)
            .Command("mit.ally.krasis", SageCommands.MitAllyKrasis, SageCommands.SpecKrasis)
            .Command("util.anti_kb", SageCommands.UtilAntiKb, SageCommands.SpecAntiKb)
            .Mitigation(SageHealing.Mitigation)
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, _) => policy.ObserveFrame(frame))
            .Resolver(ResolverLane.Gcd, "sage-gcd", policy.Gcd)
            .Resolver(ResolverLane.Ogcd, "sage-ogcd", policy.Ogcd);
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
