using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.WhiteMage;

[assembly: CombatRoutinePackage("AEAssist.ACR.WhiteMageAI")]

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>注册同一个适用于等级同步的白魔法师 PvE 循环。</summary>
public sealed class WhiteMagePackageEntry : IRoutinePackage
{
    private static readonly RotationId RotationId = new("ai.whm");

    public PackageId PackageId => new("AEAssist.ACR.WhiteMageAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
        [new(RotationId, "White Mage", "AEAssist4", [JobId.WhiteMage], MinLevel: 1, MaxLevel: 100)];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        return Rotation.Create()
            .ActionCatalog(WhiteMageActions.Catalog)
            .Ui(WhiteMageSettings.Ui)
            .Command("mit.party.temperance", WhiteMageCommands.MitPartyTemperance)
            .Command("mit.party.liturgy", WhiteMageCommands.MitPartyLiturgy)
            .Command("mit.party.plenary", WhiteMageCommands.MitPartyPlenary)
            .Command("mit.ally.benison", WhiteMageCommands.MitAllyBenison)
            .Command("mit.ally.aquaveil", WhiteMageCommands.MitAllyAquaveil)
            .Command("util.anti_kb", WhiteMageCommands.UtilAntiKb)
            .Mitigation(WhiteMageHealing.Mitigation)
            .Resolver(ResolverLane.Gcd, "white-mage-gcd", WhiteMagePolicy.Gcd)
            .Resolver(ResolverLane.Ogcd, "white-mage-ogcd", WhiteMagePolicy.Ogcd);
    }
}
