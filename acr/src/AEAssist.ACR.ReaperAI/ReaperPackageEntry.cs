using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Reaper;

[assembly: CombatRoutinePackage("AEAssist.ACR.ReaperAI", ContractVersion = CombatRoutineContractVersion.Current)]

namespace AEAssist.ACR.ReaperAI;

/// <summary>钐镰客 PvE 轮转、减伤与时间轴对齐入口。</summary>
public sealed class ReaperPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private static readonly RotationId RotationId = new("ai.rpr");
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.ReaperAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(RotationId, "Reaper", "AEAssist4", [JobId.Reaper],
            MinLevel: ReaperJobFacts.MinLevel, MaxLevel: ReaperJobFacts.MaxLevel)
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId != RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var policy = new ReaperPolicy(_host?.Services.Get<ICombatTimeline>());
        var targeting = new ReaperTargeting(policy);
        var debugPanel = new ReaperDebugPanel(policy);

        return Rotation.Create()
            .ActionCatalog(ReaperActions.Catalog)
            .Ui(ReaperSettings.Ui)
            .StandalonePanels(debugPanel)
            .Command(ReaperCommands.CommandMitPartyFeint, ReaperCommands.MitPartyFeint, ReaperCommands.SpecMitPartyFeint)
            .Command(ReaperCommands.CommandMitSelfArcaneCrest, ReaperCommands.MitSelfArcaneCrest, ReaperCommands.SpecMitSelfArcaneCrest)
            .Command(ReaperCommands.CommandUtilTrueNorth, ReaperCommands.UtilTrueNorth, ReaperCommands.SpecUtilTrueNorth)
            .Command(ReaperCommands.CommandUtilAntiKb, ReaperCommands.UtilAntiKb, ReaperCommands.SpecUtilAntiKb)
            .AoeTargeting(targeting.Select)
            .Mitigation(ReaperMitigation.Select)
            .OnEnter(_ => policy.Reset())
            .OnUpdate((frame, _) => policy.Observe(frame))
            .Resolver(ResolverLane.Pull, "reaper-pull", (frame, context) => policy.Pull(frame, context))
            .Resolver(ResolverLane.Gcd, "reaper-gcd", (frame, context) => policy.Gcd(frame, context))
            .Resolver(ResolverLane.Ogcd, "reaper-ogcd", (frame, context) => policy.Ogcd(frame, context));
    }

    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    public void Stop() => _host = null;
}
