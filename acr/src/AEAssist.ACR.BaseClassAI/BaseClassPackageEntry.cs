using AEAssist4.CombatRoutine.Contracts;

[assembly: CombatRoutinePackage("AEAssist.ACR.BaseClassAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.BaseClassAI;

/// <summary>独立的基础职业 ACR 包：承载九个基础职业的 1–30 级循环，不依赖或修改特职包。</summary>
public sealed class BaseClassPackageEntry : IRoutinePackage
{
    private readonly record struct Definition(string RotationId, string Name, JobId BaseJob);

    private static readonly Definition[] Definitions =
    [
        new("ai.gla", "Gladiator", JobId.Gladiator),
        new("ai.pgl", "Pugilist", JobId.Pugilist),
        new("ai.mrd", "Marauder", JobId.Marauder),
        new("ai.lnc", "Lancer", JobId.Lancer),
        new("ai.arc", "Archer", JobId.Archer),
        new("ai.cnj", "Conjurer", JobId.Conjurer),
        new("ai.thm", "Thaumaturge", JobId.Thaumaturge),
        new("ai.acn", "Arcanist", JobId.Arcanist),
        new("ai.rog", "Rogue", JobId.Rogue),
    ];

    public PackageId PackageId => new("AEAssist.ACR.BaseClassAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
        [.. Definitions.Select(static definition => new RotationInfo(
            new RotationId(definition.RotationId),
            definition.Name,
            "AEAssist4",
            [definition.BaseJob],
            MinLevel: 1,
            MaxLevel: 30))];

    public Rotation CreateRotation(RotationId rotationId)
    {
        var definition = Definitions.FirstOrDefault(item =>
            string.Equals(item.RotationId, rotationId.Value, StringComparison.Ordinal));
        if (definition.RotationId is null)
            throw new ArgumentOutOfRangeException(nameof(rotationId));
        return BaseClassRotations.Create(rotationId);
    }
}
