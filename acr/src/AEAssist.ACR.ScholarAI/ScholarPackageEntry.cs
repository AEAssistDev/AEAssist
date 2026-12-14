using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Scholar;

[assembly: CombatRoutinePackage("AEAssist.ACR.ScholarAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.ScholarAI;

/// <summary>注册适用于 1–100 级等级同步的学者 PvE 循环。</summary>
public sealed class ScholarPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.sch");
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.ScholarAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
        [new(RotationId, "Scholar", "AEAssist4", [JobId.Scholar], MinLevel: 1, MaxLevel: 100)];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new ScholarPolicy(_host?.Services.Get<ICombatTimeline>());
        var debugPanel = new ScholarDebugPanel(policy);
        return Rotation.Create()
            .ActionCatalog(ScholarActions.Catalog)
            .Ui(ScholarSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command("mit.party.sacred_soil", ScholarCommands.MitPartySacredSoil, ScholarCommands.SpecSacredSoil)
            .Command("mit.party.expedient", ScholarCommands.MitPartyExpedient, ScholarCommands.SpecExpedient)
            .Command("mit.party.fey_illumination", ScholarCommands.MitPartyFeyIllumination, ScholarCommands.SpecFeyIllumination)
            .Command("mit.party.seraph", ScholarCommands.MitPartySeraph, ScholarCommands.SpecSeraph)
            .Command("mit.party.seraphism", ScholarCommands.MitPartySeraphism, ScholarCommands.SpecSeraphism)
            .Command("mit.ally.excogitation", ScholarCommands.MitAllyExcogitation, ScholarCommands.SpecExcogitation)
            .Command("mit.ally.protraction", ScholarCommands.MitAllyProtraction, ScholarCommands.SpecProtraction)
            .Command("util.anti_kb", ScholarCommands.UtilAntiKb, ScholarCommands.SpecSurecast)
            .Mitigation(ScholarHealing.Mitigation)
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, _) => policy.ObserveFrame(frame))
            .Resolver(ResolverLane.Pull, "scholar-pull", policy.Pull)
            .Resolver(ResolverLane.Gcd, "scholar-gcd", policy.Gcd)
            .Resolver(ResolverLane.Ogcd, "scholar-ogcd", policy.Ogcd);
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
