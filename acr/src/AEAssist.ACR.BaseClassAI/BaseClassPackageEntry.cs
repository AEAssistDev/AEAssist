using AEAssist.ACR.BardAI;
using AEAssist.ACR.BlackMageAI;
using AEAssist.ACR.DragoonAI;
using AEAssist.ACR.MonkAI;
using AEAssist.ACR.NinjaAI;
using AEAssist.ACR.PaladinAI;
using AEAssist.ACR.SummonerAI;
using AEAssist.ACR.WarriorAI;
using AEAssist.ACR.WhiteMageAI;
using AEAssist4.CombatRoutine.Contracts;

[assembly: CombatRoutinePackage("AEAssist.ACR.BaseClassAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.BaseClassAI;

/// <summary>独立的基础职业 ACR 包：承载九个基础职业的 1–30 级循环，不修改各特职包。</summary>
public sealed class BaseClassPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private readonly record struct Definition(
        string RotationId,
        string Name,
        JobId BaseJob,
        JobId Job,
        string JobRotationId,
        Func<IRoutinePackage> CreatePackage);

    private static readonly Definition[] Definitions =
    [
        new("ai.gla", "Gladiator", JobId.Gladiator, JobId.Paladin, "ai.pld", static () => new PaladinPackageEntry()),
        new("ai.pgl", "Pugilist", JobId.Pugilist, JobId.Monk, "ai.mnk", static () => new MonkPackageEntry()),
        new("ai.mrd", "Marauder", JobId.Marauder, JobId.Warrior, "ai.war", static () => new WarriorPackageEntry()),
        new("ai.lnc", "Lancer", JobId.Lancer, JobId.Dragoon, "ai.drg", static () => new DragoonPackageEntry()),
        new("ai.arc", "Archer", JobId.Archer, JobId.Bard, "ai.bard", static () => new BardAiPackageEntry()),
        new("ai.cnj", "Conjurer", JobId.Conjurer, JobId.WhiteMage, "ai.whm", static () => new WhiteMagePackageEntry()),
        new("ai.thm", "Thaumaturge", JobId.Thaumaturge, JobId.BlackMage, "ai.blm", static () => new BlackMagePackageEntry()),
        new("ai.acn", "Arcanist", JobId.Arcanist, JobId.Summoner, "ai.smn", static () => new SummonerPackageEntry()),
        new("ai.rog", "Rogue", JobId.Rogue, JobId.Ninja, "ai.nin", static () => new NinjaPackageEntry()),
    ];

    private readonly List<IRoutinePackage> _jobPackages = [];
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.BaseClassAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
        [.. Definitions.Select(static definition => new RotationInfo(
            new RotationId(definition.RotationId),
            definition.Name,
            "AEAssist4",
            [definition.BaseJob],
            MinLevel: 1,
            MaxLevel: 30))];

    public void Start(ICombatRoutineHostAbilities host)
    {
        _host = host;
        foreach (var package in _jobPackages)
            (package as ICombatRoutinePackageHost)?.Start(host);
    }

    public void Stop()
    {
        foreach (var package in _jobPackages)
            (package as ICombatRoutinePackageHost)?.Stop();
        _jobPackages.Clear();
        _host = null;
    }

    public Rotation CreateRotation(RotationId rotationId)
    {
        var definition = Definitions.FirstOrDefault(item =>
            string.Equals(item.RotationId, rotationId.Value, StringComparison.Ordinal));
        if (definition.RotationId is null)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var package = definition.CreatePackage();
        if (_host is { } host)
            (package as ICombatRoutinePackageHost)?.Start(host);
        _jobPackages.Add(package);

        var jobRotation = package.CreateRotation(new RotationId(definition.JobRotationId)).Freeze();
        return BaseClassRotationWrapper.Wrap(jobRotation, definition.Job, definition.RotationId);
    }
}
