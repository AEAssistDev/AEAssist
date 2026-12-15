using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.WhiteMage;

[assembly: CombatRoutinePackage("AEAssist.ACR.WhiteMageAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>注册同一个适用于等级同步的白魔法师 PvE 循环。</summary>
public sealed class WhiteMagePackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.whm");
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.WhiteMageAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
        [new(RotationId, "White Mage", "AEAssist4", [JobId.WhiteMage], MinLevel: 1, MaxLevel: 100)];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new WhiteMagePolicy(_host?.Services.Get<ICombatTimeline>());
        var debugPanel = new WhiteMageDebugPanel(policy);
        return Rotation.Create()
            .ActionCatalog(WhiteMageActions.Catalog)
            .Ui(WhiteMageSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command("mit.party.temperance", WhiteMageCommands.MitPartyTemperance, WhiteMageCommands.SpecTemperance)
            .Command("mit.party.liturgy", WhiteMageCommands.MitPartyLiturgy, WhiteMageCommands.SpecLiturgy)
            .Command("mit.party.plenary", WhiteMageCommands.MitPartyPlenary, WhiteMageCommands.SpecPlenary)
            .Command("mit.ally.benison", WhiteMageCommands.MitAllyBenison, WhiteMageCommands.SpecBenison)
            .Command("mit.ally.aquaveil", WhiteMageCommands.MitAllyAquaveil, WhiteMageCommands.SpecAquaveil)
            .Command("util.anti_kb", WhiteMageCommands.UtilAntiKb, WhiteMageCommands.SpecAntiKb)
            .Mitigation(policy.Healing.Mitigation)
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, _) => policy.ObserveFrame(frame))
            .Resolver(ResolverLane.Gcd, "white-mage-gcd", policy.Gcd)
            .Resolver(ResolverLane.Ogcd, "white-mage-ogcd", policy.Ogcd);
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
