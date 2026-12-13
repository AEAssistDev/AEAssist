using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Astrologian;

[assembly: CombatRoutinePackage("AEAssist.ACR.AstrologianAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.AstrologianAI;

/// <summary>注册 1–100 级等级同步占星术士 PvE 循环包。</summary>
public sealed class AstrologianPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.ast");
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.AstrologianAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
        [new(RotationId, "Astrologian", "AEAssist4", [JobId.Astrologian], MinLevel: 1, MaxLevel: 100)];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new AstrologianPolicy(_host?.Services.Get<ICombatTimeline>());
        var debugPanel = new AstrologianDebugPanel(policy);
        return Rotation.Create()
            .ActionCatalog(AstrologianActions.Catalog)
            .Ui(AstrologianSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command("mit.party.collective_unconscious", AstrologianCommands.MitPartyCollectiveUnconscious, AstrologianCommands.SpecCollectiveUnconscious)
            .Command("mit.party.neutral_sect", AstrologianCommands.MitPartyNeutralSect, AstrologianCommands.SpecNeutralSect)
            .Command("mit.party.macrocosmos", AstrologianCommands.MitPartyMacrocosmos, AstrologianCommands.SpecMacrocosmos)
            .Command("mit.party.earthly_star", policy.PlaceOrDetonateStar, AstrologianCommands.SpecEarthlyStar)
            .Command(AstrologianSettings.HotkeyDetonateStar, AstrologianCommands.DetonateStar, AstrologianCommands.SpecDetonateStar)
            .Command("mit.ally.exaltation", AstrologianCommands.MitAllyExaltation, AstrologianCommands.SpecExaltation)
            .Command("mit.ally.celestial_intersection", AstrologianCommands.MitAllyCelestialIntersection, AstrologianCommands.SpecCelestialIntersection)
            .Command("util.anti_kb", AstrologianCommands.UtilAntiKb, AstrologianCommands.SpecSurecast)
            .Mitigation(AstrologianHealing.Mitigation)
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, _) => policy.ObserveFrame(frame))
            .Resolver(ResolverLane.Always, "astrologian-countdown", policy.Countdown)
            .Resolver(ResolverLane.Gcd, "astrologian-gcd", policy.Gcd)
            .Resolver(ResolverLane.Ogcd, "astrologian-ogcd", policy.Ogcd);
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
